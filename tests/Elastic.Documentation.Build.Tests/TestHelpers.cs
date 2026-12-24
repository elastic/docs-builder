// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Catalog;
using System.Collections.Frozen;
using System.IO.Abstractions;
using System.Text.Json.Serialization.Metadata;
using Actions.Core;
using Actions.Core.Services;
using Actions.Core.Summaries;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Search;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Versions;
using FakeItEasy;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Build.Tests;

public static class TestHelpers
{
	/// <summary>Every well-known versioning system but the none sentinel, so a test that counts the build's warnings does not count G90's.</summary>
	public static VersioningSystemCatalog CompleteVersioningSystems() =>
		new()
		{
			VersioningSystems = VersioningSystemId
				.GetWellKnown()
				.Where(id => id != VersioningSystemId.None)
				.ToDictionary(
					id => id,
					id => new VersioningSystem { Id = id, Base = new SemVersion(1, 0, 0), Current = new SemVersion(2, 0, 0) }
				)
		};

	public static IConfigurationContext CreateConfigurationContext(
		IFileSystem fileSystem,
		VersioningSystemCatalog? versionsConfiguration = null,
		ProductCatalog? productsConfiguration = null
	)
	{
		versionsConfiguration ??= new VersioningSystemCatalog
		{
			VersioningSystems = new Dictionary<VersioningSystemId, VersioningSystem>
			{
				{
					VersioningSystemId.Stack,
					new VersioningSystem
					{
						Id = VersioningSystemId.Stack,
						Current = new SemVersion(8, 0, 0),
						Base = new SemVersion(8, 0, 0)
					}
				}
			},
		};

		if (productsConfiguration is null)
		{
			var products = new Dictionary<string, Product>
			{
				{
					"elasticsearch",
					new Product
					{
						Id = "elasticsearch",
						DisplayName = "Elasticsearch",
						VersioningSystem = versionsConfiguration.GetVersioningSystem(VersioningSystemId.Stack)
					}
				}
			};
			productsConfiguration = new ProductCatalog { Products = products.ToFrozenDictionary() };
		}

		var search = new SearchTuning { Synonyms = [], Rules = [], DiminishTerms = [] };
		return new ConfigurationContext
		{
			Endpoints = new DocumentationEndpoints { Elasticsearch = ElasticsearchEndpoint.Default, },
			ConfigurationFileProvider = new ConfigurationFileProvider(new TestLoggerFactory(), new ConfigurationFileSystem(fileSystem)),
			Catalog = new GlobalCatalog(versionsConfiguration, productsConfiguration, new LegacyUrlMappingCatalog { Mappings = [] }),
			SearchTuning = search,
		};
	}
}

/// <summary>
/// A throwaway directory below <c>.artifacts</c>, removed on dispose. ScopedFileSystem only permits
/// writes under the working directory root, so the system temp folder is not an option here.
/// </summary>
public sealed class ScopedTempDirectory : IDisposable
{
	public ScopedTempDirectory(IFileSystem fileSystem, string prefix)
	{
		Directory = fileSystem.DirectoryInfo.New(
			fileSystem.Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "test-temp", $"{prefix}-{Guid.NewGuid():N}")
		);
		Directory.Create();
	}

	public IDirectoryInfo Directory { get; }

	public string FullName => Directory.FullName;

	public void Dispose()
	{
		try
		{
			Directory.Delete(recursive: true);
		}
		catch (IOException)
		{
			// a leftover directory under .artifacts must never fail a passing test
		}
		catch (UnauthorizedAccessException)
		{
			// same
		}
	}
}

/// <summary>
/// A no-op implementation of ICoreService for testing.
/// </summary>
#pragma warning disable IDE0060 // Remove unused parameter - required by interface
public sealed class NullCoreService : ICoreService
{
	public string GetInput(string name, InputOptions? options) => string.Empty;
	public string[] GetMultilineInput(string name, InputOptions? options = null) => [];
	public bool GetBoolInput(string name, InputOptions? options = null) => false;
	public ValueTask SetOutputAsync<T>(string name, T value, JsonTypeInfo<T>? typeInfo = null) => ValueTask.CompletedTask;
	public ValueTask ExportVariableAsync(string name, string value) => ValueTask.CompletedTask;
	public void SetSecret(string secret) { }
	public ValueTask AddPathAsync(string inputPath) => ValueTask.CompletedTask;
	public void SetFailed(string message) { }
	public void SetCommandEcho(bool enabled) { }
	public void WriteDebug(string message) { }
	public void WriteError(string message, AnnotationProperties? properties = null) { }
	public void WriteWarning(string message, AnnotationProperties? properties = null) { }
	public void WriteNotice(string message, AnnotationProperties? properties = null) { }
	public void WriteInfo(string message) { }
	public void StartGroup(string name) { }
	public void EndGroup() { }
	public ValueTask<T> GroupAsync<T>(string name, Func<ValueTask<T>> action) => action();
	public ValueTask SaveStateAsync<T>(string name, T value, JsonTypeInfo<T>? typeInfo = null) => ValueTask.CompletedTask;
	public string GetState(string name) => string.Empty;
	public Summary Summary { get; } = new();
	public bool IsDebug => false;
}
#pragma warning restore IDE0060

public class TestLoggerFactory : ILoggerFactory
{
	public void AddProvider(ILoggerProvider provider) { }
	public ILogger CreateLogger(string categoryName) => new TestLogger();

	public void Dispose() => GC.SuppressFinalize(this);
}

public class TestLogger : ILogger
{
	public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
	public bool IsEnabled(LogLevel logLevel) => true;
	public void Log<TState>(
		LogLevel logLevel,
		EventId eventId,
		TState state,
		Exception? exception,
		Func<TState, Exception?, string> formatter
	) => TestContext.Current?.Output.WriteLine($"[{logLevel}] {formatter(state, exception)}");
}
