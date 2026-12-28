// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Microsoft.Extensions.Logging;

namespace Elastic.Markdown.Exporters;

public class ConfigurationExporter(
	ILoggerFactory logFactory,
	ConfigurationFileProvider configurationFileProvider,
	IDocumentationContext context
) : IMarkdownExporter
{
	private readonly ILogger<ConfigurationExporter> _logger = logFactory.CreateLogger<ConfigurationExporter>();

	/// <inheritdoc />
	public ValueTask StartAsync(CancellationToken ctx = default) => default;

	/// <inheritdoc />
	public ValueTask StopAsync(CancellationToken ctx = default) => default;

	/// <inheritdoc />
	public ValueTask<bool> ExportAsync(MarkdownExportFileContext fileContext, CancellationToken ctx) => default;

	/// <inheritdoc />
	public ValueTask<bool> FinishExportAsync(IDirectoryInfo outputFolder, CancellationToken ctx)
	{
		var fs = context.WriteFileSystem;
		var outputDirectory = context.OutputDirectory;
		var configFolder = fs.DirectoryInfo.New(Path.Join(outputDirectory.FullName, "config"));
		if (!configFolder.Exists)
			configFolder.Create();

		_logger.LogInformation("Exporting configuration");

		var assemblerConfig = configurationFileProvider.AssemblerFile;
		_logger.LogInformation("Exporting {Name} to {ConfigFolder}", assemblerConfig.Name, configFolder.FullName);
		CopyInto(assemblerConfig, Path.Join(configFolder.FullName, assemblerConfig.Name));

		var navigationConfig = configurationFileProvider.NavigationFile;
		_logger.LogInformation("Exporting {Name} to {ConfigFolder}", navigationConfig.Name, configFolder.FullName);
		CopyInto(navigationConfig, Path.Join(configFolder.FullName, navigationConfig.Name));

		var legacyUrlMappingsConfig = configurationFileProvider.LegacyUrlMappingsFile;
		_logger.LogInformation("Exporting {Name} to {ConfigFolder}", legacyUrlMappingsConfig.Name, configFolder.FullName);
		CopyInto(legacyUrlMappingsConfig, Path.Join(configFolder.FullName, legacyUrlMappingsConfig.Name));

		var versionsConfig = configurationFileProvider.VersionFile;
		_logger.LogInformation("Exporting {Name} to {ConfigFolder}", versionsConfig.Name, configFolder.FullName);
		CopyInto(versionsConfig, Path.Join(configFolder.FullName, versionsConfig.Name));

		var productsConfig = configurationFileProvider.ProductsFile;
		_logger.LogInformation("Exporting {Name} to {ConfigFolder}", productsConfig.Name, configFolder.FullName);
		CopyInto(productsConfig, Path.Join(configFolder.FullName, productsConfig.Name));

		return default;
	}

	// the source may live on another file system than the output: a fake build keeps its configuration in memory and writes the site to disk
	private void CopyInto(IFileInfo source, string destination) =>
		context.WriteFileSystem.File.WriteAllBytes(destination, source.FileSystem.File.ReadAllBytes(source.FullName));
}
