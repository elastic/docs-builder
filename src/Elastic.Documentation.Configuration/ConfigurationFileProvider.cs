// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text.RegularExpressions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Converters;
using Elastic.Documentation.Configuration.Serialization;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Publishing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SharpYaml;

namespace Elastic.Documentation.Configuration;

public partial class ConfigurationFileProvider : IDisposable
{
	private readonly IAppDataFileSystem _fileSystem;
	private readonly string _assemblyName;
	private readonly ILogger<ConfigurationFileProvider> _logger;
	private const string InUseMarkerFileName = ".in-use";
	private static readonly TimeSpan MinOrphanAge = TimeSpan.FromMinutes(5);
	private static readonly TimeSpan UnmarkedOrphanAge = TimeSpan.FromHours(1);
	private static int StaleSweptOnce;
	private readonly FileSystemStream? _inUseMarker;

	public static YamlSerializerOptions DeserializerOptions { get; } = YamlStaticContext.Default.CreateOptions(
		o => (o with
		{
			Converters =
			[
				new HintTypeSetConverter(),
				new DurationYamlConverter(),
				new ApplicableToYamlConverter([]),
				new TocItemYamlConverter(new ApplicableToYamlConverter([])),
				new TocItemCollectionYamlConverter(new TocItemYamlConverter(new ApplicableToYamlConverter([]))),
				new SiteTableOfContentsRefYamlConverter(),
				new SiteTableOfContentsCollectionYamlConverter(new SiteTableOfContentsRefYamlConverter()),
				new ApiProductEntryConverter(),
				new ApiProductSequenceConverter(new ApiProductEntryConverter())
			],
			// config/*.yml (assembler.yml, versions.yml, legacy-url-mappings.yml) use YAML anchors/aliases
			// (e.g. `stack: &stack ... / beats: *stack`) to avoid repetition. Without this, the generated
			// reader throws when it encounters an alias token for an object-typed member. Read-only options,
			// so the write-side anchor-emission behavior this also enables never applies here.
			ReferenceHandling = YamlReferenceHandling.Preserve
		}).WithUnmappedKeysThrowing()
	);

	/// <summary>
	/// Deserializes YAML content using the shared configuration <see cref="DeserializerOptions"/>.
	/// </summary>
	public static T Deserialize<T>(string yaml, string? sourceName = null) =>
		YamlSerializer.Deserialize<T>(yaml, OptionsFor(sourceName))
			?? throw new InvalidOperationException($"Failed to deserialize YAML into '{typeof(T)}'.");

	/// <summary>
	/// Deserializes YAML content using the shared configuration <see cref="DeserializerOptions"/>, reporting
	/// unknown keys to <paramref name="collector"/> instead of silently skipping them.
	/// </summary>
	public static T Deserialize<T>(string yaml, IDiagnosticsCollector collector, string sourceName) =>
		YamlSerializer.Deserialize<T>(yaml, OptionsWithDiagnostics(collector, sourceName))
			?? throw new InvalidOperationException($"Failed to deserialize YAML into '{typeof(T)}'.");

	/// <summary>
	/// Deserializes YAML content using the shared configuration <see cref="DeserializerOptions"/>.
	/// </summary>
	public static T Deserialize<T>(TextReader reader, string? sourceName = null) =>
		YamlSerializer.Deserialize<T>(reader, OptionsFor(sourceName))
			?? throw new InvalidOperationException($"Failed to deserialize YAML into '{typeof(T)}'.");

	/// <summary>
	/// Deserializes YAML content using the shared configuration <see cref="DeserializerOptions"/>, reporting
	/// unknown keys to <paramref name="collector"/> instead of silently skipping them.
	/// </summary>
	public static T Deserialize<T>(TextReader reader, IDiagnosticsCollector collector, string sourceName) =>
		YamlSerializer.Deserialize<T>(reader, OptionsWithDiagnostics(collector, sourceName))
			?? throw new InvalidOperationException($"Failed to deserialize YAML into '{typeof(T)}'.");

	// DeserializerOptions throws on unknown keys; only the file name needs adding for a useful message.
	private static YamlSerializerOptions OptionsFor(string? sourceName) =>
		sourceName is null ? DeserializerOptions : DeserializerOptions with { SourceName = sourceName };

	/// <summary>
	/// Clones <see cref="DeserializerOptions"/> with <see cref="YamlSerializerOptions.SourceName"/> and
	/// <see cref="YamlSerializerOptions.UnmappedMemberCallback"/> set for a single call, so unknown keys
	/// surface as file-qualified errors instead of failing the whole deserialization. See
	/// <see cref="YamlUnmappedMemberDiagnostics"/>.
	/// </summary>
	private static YamlSerializerOptions OptionsWithDiagnostics(IDiagnosticsCollector collector, string sourceName) =>
		DeserializerOptions.WithUnmappedReporting(new YamlUnmappedMemberReporting(collector, sourceName));

	public ConfigurationSource ConfigurationSource { get; }

	public string? GitReference { get; }

	public ConfigurationFileProvider(
		ILoggerFactory logFactory,
		IAppDataFileSystem fileSystem,
		bool skipPrivateRepositories = false,
		ConfigurationSource? configurationSource = null
	)
	{
		_logger = logFactory.CreateLogger<ConfigurationFileProvider>();
		_fileSystem = fileSystem;
		_assemblyName = typeof(ConfigurationFileProvider).Assembly.GetName().Name!;
		SkipPrivateRepositories = skipPrivateRepositories;
		// Use a unique subdirectory per instance to avoid file-locking collisions when
		// multiple processes or parallel tests share the same ApplicationData path.
		var configRuntimeParent = fileSystem.Path.Join(Paths.ApplicationData.FullName, "config-runtime");
		var configRuntimeDir = fileSystem.Path.Join(configRuntimeParent, Guid.NewGuid().ToString("N"));
		TemporaryDirectory = fileSystem.DirectoryInfo.New(configRuntimeDir);
		TemporaryDirectory.Create();
		_inUseMarker = HoldInUseMarker(fileSystem, configRuntimeDir);

		// Best-effort sweep of directories left by prior (crashed) processes, once per process.
		if (Interlocked.CompareExchange(ref StaleSweptOnce, 1, 0) == 0)
			SweepStaleConfigRuntimeDirs(fileSystem, configRuntimeParent, DateTime.UtcNow);

		// TODO: This doesn't work as expected if a github actions consumer repo has a `config` directory.
		// ConfigurationSource = configurationSource ?? (
		// 	fileSystem.Directory.Exists(LocalConfigurationDirectory)
		// 		? ConfigurationSource.Local : ConfigurationSource.Embedded
		// 	);
		if (configurationSource is { } source)
			ConfigurationSource = source;
		else
		{
			string[] spotChecks = ["navigation.yml", "versions.yml", "products.yml", "assembler.yml", "search.yml"];
			var defaultSource = fileSystem.Directory.Exists(LocalConfigurationDirectory)
				&& spotChecks.All(f => fileSystem.File.Exists(Path.Join(LocalConfigurationDirectory, f)))
				? ConfigurationSource.Local
				: ConfigurationSource.Embedded;
			ConfigurationSource = defaultSource;
		}

		if (ConfigurationSource == ConfigurationSource.Local && !fileSystem.Directory.Exists(LocalConfigurationDirectory))
			throw new Exception(
				$"Required directory form {nameof(ConfigurationSource)}.{nameof(ConfigurationSource.Local)} directory {LocalConfigurationDirectory} does not exist."
			);

		if (ConfigurationSource == ConfigurationSource.Remote && !fileSystem.Directory.Exists(AppDataConfigurationDirectory))
			throw new Exception(
				$"Required directory form {nameof(ConfigurationSource)}.{nameof(ConfigurationSource.Remote)} directory {AppDataConfigurationDirectory} does not exist."
			);

		var path = GetAppDataPath("git-ref.txt");
		if (_fileSystem.File.Exists(path))
			GitReference = _fileSystem.File.ReadAllText(path);
		else if (ConfigurationSource == ConfigurationSource.Remote)
			throw new Exception($"Can not read git-ref.txt in directory {LocalConfigurationDirectory}");

		if (ConfigurationSource == ConfigurationSource.Remote)
		{
			_logger.LogInformation(
				"{ConfigurationSource}: git ref '{GitReference}', in {Directory}",
				$"{nameof(ConfigurationSource)}.{nameof(ConfigurationSource.Remote)}",
				GitReference,
				AppDataConfigurationDirectory
			);
		}

		if (ConfigurationSource == ConfigurationSource.Local)
		{
			_logger.LogInformation(
				"{ConfigurationSource}: located {Directory}",
				$"{nameof(ConfigurationSource)}.{nameof(ConfigurationSource.Local)}",
				LocalConfigurationDirectory
			);
		}
		if (ConfigurationSource == ConfigurationSource.Embedded)
		{
			_logger.LogInformation(
				"{ConfigurationSource} using embedded in binary configuration",
				$"{nameof(ConfigurationSource)}.{nameof(ConfigurationSource.Embedded)}"
			);
		}

		VersionFile = CreateTemporaryConfigurationFile("versions.yml");
		ProductsFile = CreateTemporaryConfigurationFile("products.yml");
		AssemblerFile = CreateTemporaryConfigurationFile("assembler.yml");
		NavigationFile = CreateTemporaryConfigurationFile("navigation.yml");
		LegacyUrlMappingsFile = CreateTemporaryConfigurationFile("legacy-url-mappings.yml");
		// reading from synonyms.yml is temporary. If you spot this again as a future reader, feel free to remove it.
		(SearchFile, SearchFileSourceName) = CreateTemporaryConfigurationFileFrom("search.yml", "synonyms.yml");
		RelatedLearningFile = CreateTemporaryConfigurationFile("related-learning.yml");
	}

	public bool SkipPrivateRepositories { get; }

	private IDirectoryInfo TemporaryDirectory { get; }

	public IFileInfo NavigationFile { get; private set; }

	public IFileInfo VersionFile { get; }

	public IFileInfo ProductsFile { get; }

	public IFileInfo AssemblerFile { get; }

	public IFileInfo LegacyUrlMappingsFile { get; }

	public IFileInfo SearchFile { get; }

	/// <summary>The name of the file <see cref="SearchFile"/> was copied from: <c>search.yml</c>, or the legacy <c>synonyms.yml</c> it falls back to.</summary>
	public string SearchFileSourceName { get; }

	public IFileInfo RelatedLearningFile { get; }

	/// <summary>
	/// Repoints <see cref="NavigationFile"/> at <c>config/navigation_preview.yml</c>.
	/// Must be called before any reader accesses <see cref="NavigationFile"/> —
	/// the intended caller is <c>AssembleContext</c>'s constructor.
	/// Falls back to <c>navigation.yml</c> when no preview file is present (safe for old remote refs).
	/// </summary>
	public IFileInfo UseNavigationPreview()
	{
		_logger.LogInformation("Feature flag navigation-preview: loading navigation from navigation_preview.yml");
		NavigationFile = CreateTemporaryConfigurationFile("navigation_preview.yml", "navigation.yml");
		return NavigationFile;
	}

	public IFileInfo CreateNavigationFile(AssemblyConfiguration configuration)
	{
		var privateRepositories = configuration.PrivateRepositories;
		if (privateRepositories.Count == 0 || !SkipPrivateRepositories)
			return NavigationFile;

		var targets = string.Join("|", privateRepositories.Keys);

		var tempFile = Path.Join(TemporaryDirectory.FullName, "navigation.filtered.yml");
		if (_fileSystem.File.Exists(tempFile))
			return NavigationFile;

		_logger.LogInformation("Filtering navigation file to remove private repositories");

		// This routine removes `toc: `'s linking to private repositories and reindents any later lines if needed.
		// This will make any public children in the nav move up one place.
		var spacing = -1;
		var reindenting = -1;
		foreach (var l in _fileSystem.File.ReadAllLines(NavigationFile.FullName))
		{
			var line = l;
			if (spacing > -1 && !string.IsNullOrWhiteSpace(line) && !line.StartsWith(new string(' ', spacing), StringComparison.Ordinal))
			{
				spacing = -1;
				reindenting = -1;
			}

			if (spacing != -1 && Regex.IsMatch(line, $@"^\s{{{spacing}}}\S", RegexOptions.None, RegexTimeouts.MatchTimeout))
			{
				spacing = -1;
				reindenting = -1;
			}
			else if (spacing != -1 && Regex.IsMatch(line, $@"^(\s{{{spacing + 3},}})\S", RegexOptions.None, RegexTimeouts.MatchTimeout))
			{
				var matches = Regex.Match(
					line,
					$@"^(?<spacing>\s{{{spacing}}})(?<remainder>.+)$",
					RegexOptions.None,
					RegexTimeouts.MatchTimeout
				);
				line = $"{new string(' ', Math.Max(0, spacing - 4))}{matches.Groups["remainder"].Value}";
				reindenting = spacing;
			}

			if (spacing == -1 && TocPrefixRegex().IsMatch(line))
			{
				var matches = Regex.Match(
					line,
					$@"^(?<spacing>\s+)-\s?toc:\s?(?:{targets})\:",
					RegexOptions.None,
					RegexTimeouts.MatchTimeout
				);
				if (matches.Success)
					spacing = matches.Groups["spacing"].Value.Length;
				if (spacing == 0)
					spacing = -1;
			}

			if (spacing == -1 || reindenting > 0)
				_fileSystem.File.AppendAllLines(tempFile, [line]);
		}

		if (
			configuration.AvailableRepositories.TryGetValue("docs-builder", out var docsBuildRepository)
			&& docsBuildRepository is { Skip: false, Path: not null }
		)
		{
			// language=yaml
			_fileSystem.File.AppendAllText(
				tempFile,
				"""

						  - toc: docs-builder://
						    path_prefix: reference/docs-builder
						    children:
						      - toc: docs-builder://development
						        path_prefix: reference/docs-builder/dev
						        children:
						          - toc: docs-builder://development/link-validation
						            path_prefix: reference/docs-builder/dev/link-val
						"""
			);
		}
		NavigationFile = _fileSystem.FileInfo.New(tempFile);
		return NavigationFile;
	}

	public void Dispose()
	{
		// Release the marker first: Windows cannot delete a directory that holds an open file.
		_inUseMarker?.Dispose();
		try
		{
			TemporaryDirectory.Delete(recursive: true);
		}
		catch { /* best-effort: the directory may already be gone */ }
		GC.SuppressFinalize(this);
	}

	// Held open for the life of the provider, so another process can tell this directory is in use.
	private static FileSystemStream? HoldInUseMarker(IFileSystem fileSystem, string directory)
	{
		try
		{
			return fileSystem.FileStream.New(
				fileSystem.Path.Join(directory, InUseMarkerFileName),
				FileMode.Create,
				FileAccess.Write,
				FileShare.None
			);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			// The directory is not writable: the age check alone applies.
			return null;
		}
	}

	internal static void SweepStaleConfigRuntimeDirs(IFileSystem fileSystem, string parentDir, DateTime nowUtc)
	{
		try
		{
			foreach (var dir in fileSystem.Directory.EnumerateDirectories(parentDir))
			{
				try
				{
					if (IsOrphaned(fileSystem, dir, nowUtc))
						fileSystem.Directory.Delete(dir, recursive: true);
				}
				catch { /* best-effort per directory */ }
			}
		}
		catch { /* best-effort: parent may not exist yet */ }
	}

	private static bool IsOrphaned(IFileSystem fileSystem, string directory, DateTime nowUtc)
	{
		var age = nowUtc - fileSystem.Directory.GetCreationTimeUtc(directory);
		// A new directory may belong to a process that has not taken its marker yet.
		if (age < MinOrphanAge)
			return false;

		var marker = fileSystem.Path.Join(directory, InUseMarkerFileName);
		// No marker means a version that predates it. Only an hour-old directory is safe to take.
		if (!fileSystem.File.Exists(marker))
			return age >= UnmarkedOrphanAge;

		try
		{
			// A live provider holds the marker exclusively, so being able to open it means its process is gone.
			using var _ = fileSystem.FileStream.New(marker, FileMode.Open, FileAccess.Write, FileShare.None);
			return true;
		}
		catch (IOException)
		{
			return false;
		}
	}

	private IFileInfo CreateTemporaryConfigurationFile(string fileName, string? fallback = null) =>
		CreateTemporaryConfigurationFileFrom(fileName, fallback).File;

	private (IFileInfo File, string SourceName) CreateTemporaryConfigurationFileFrom(string fileName, string? fallback = null)
	{
		var (reader, sourceName) = GetLocalOrEmbedded(fileName, fallback);
		using var stream = reader;
		var context = stream.ReadToEnd();
		var fi = _fileSystem.FileInfo.New(Path.Join(TemporaryDirectory.FullName, fileName));
		_fileSystem.File.WriteAllText(fi.FullName, context);
		return (fi, sourceName);
	}

	private (StreamReader Reader, string SourceName) GetLocalOrEmbedded(string fileName, string? fallback = null)
	{
		var localPath = GetLocalPath(fileName);
		if (ConfigurationSource == ConfigurationSource.Local)
		{
			if (_fileSystem.File.Exists(localPath))
			{
				var reader = _fileSystem.File.OpenText(localPath);
				return (reader, fileName);
			}
			var fallbackPath = fallback is not null ? GetLocalPath(fallback) : null;
			if (fallbackPath is not null && _fileSystem.File.Exists(fallbackPath))
			{
				var reader = _fileSystem.File.OpenText(fallbackPath);
				return (reader, fallback!);
			}
			throw new Exception($"Can not read {fileName} in directory {LocalConfigurationDirectory}");
		}

		var appDataPath = GetAppDataPath(fileName);
		if (ConfigurationSource == ConfigurationSource.Remote)
		{
			if (_fileSystem.File.Exists(appDataPath))
			{
				var reader = _fileSystem.File.OpenText(appDataPath);
				return (reader, fileName);
			}
			var fallbackPath = fallback is not null ? GetAppDataPath(fallback) : null;
			if (fallbackPath is not null && _fileSystem.File.Exists(fallbackPath))
			{
				var reader = _fileSystem.File.OpenText(fallbackPath);
				return (reader, fallback!);
			}
			throw new Exception($"Can not read {fileName} in directory {AppDataConfigurationDirectory}");
		}
		return GetEmbeddedStream(fileName, fallback);
	}

	private (StreamReader Reader, string SourceName) GetEmbeddedStream(string fileName, string? fallback = null)
	{
		var assembly = typeof(ConfigurationFileProvider).Assembly;
		var sourceName = fileName;
		var resourceStream = assembly.GetManifestResourceStream($"{_assemblyName}.{fileName}");
		if (resourceStream is null && fallback is not null)
		{
			sourceName = fallback;
			resourceStream = assembly.GetManifestResourceStream($"{_assemblyName}.{fallback}");
		}
		return (new StreamReader(
			resourceStream ?? throw new Exception($"Can not read embedded resource {fileName}"),
			leaveOpen: false
		), sourceName);
	}

	public static string AppDataConfigurationDirectory { get; } = Path.Join(Paths.ApplicationData.FullName, "config-clone", "config");
	public static string LocalConfigurationDirectory { get; } = Path.Join(Directory.GetCurrentDirectory(), "config");

	private static string GetLocalPath(string file) => Path.Join(LocalConfigurationDirectory, file);
	private static string GetAppDataPath(string file) => Path.Join(AppDataConfigurationDirectory, file);

	[GeneratedRegex(@"^\s+-?\s?toc:\s?", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex TocPrefixRegex();
}

public static class ConfigurationFileProviderServiceCollectionExtensions
{
	public static IServiceCollection AddConfigurationFileProvider(
		this IServiceCollection services,
		bool skipPrivateRepositories,
		ConfigurationSource? configurationSource,
		Action<IServiceCollection, ConfigurationFileProvider> configure
	)
	{
		using var sp = services.BuildServiceProvider();
		var logFactory = sp.GetRequiredService<ILoggerFactory>();
		var provider = new ConfigurationFileProvider(
			logFactory,
			new ConfigurationFileSystem(),
			skipPrivateRepositories,
			configurationSource
		);
		_ = services.AddSingleton(provider);
		configure(services, provider);
		return services;
	}
}
