// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Markdown.Exporters;
using Elastic.Markdown.IO;

namespace Elastic.Markdown.Tests.DetectionRules;

public class DetectionRuleExportTests
{
	[Test]
	[Arguments("linux/kernel_ring_buffer")]
	[Arguments("index")]
	public async Task GenerateAll_RuleOutsideDocsFolder_WritesMarkdownNextToHtml(string ruleName)
	{
		var ctx = TestContext.Current!.Execution.CancellationToken;
		// The write scope allows the system temp folder. Use the test output directory so the fixture
		// can exercise an output path whose siblings are outside the write scope.
		var root = Directory.CreateDirectory(Path.Join(AppContext.BaseDirectory, $"docs-builder-rules-{Guid.NewGuid():N}"));
		try
		{
			var repo = root.CreateSubdirectory("repo");
			WriteFile(
				repo,
				"docs/docset.yml",
				//language=yaml
				"""
				project: test
				extensions:
				  - detection-rules
				toc:
				  - file: index.md
				  - file: rules.md
				    detection_rules:
				      - ../rules
				"""
			);
			WriteFile(repo, "docs/index.md", "# Home");
			WriteFile(repo, "docs/rules.md", "# Rules");
			WriteFile(
				repo,
				$"rules/{ruleName}.toml",
				//language=toml
				"""
				[metadata]
				creation_date = "2024/08/01"
				maturity = "production"

				[rule]
				author = ["Elastic"]
				description = "Test rule"
				name = "Kernel Ring Buffer"
				rule_id = "abc-123"
				risk_score = 47
				severity = "medium"
				type = "query"
				license = "Elastic License v2"
				language = "kuery"
				query = "process.name : evil.exe"
				"""
			);
			_ = repo.CreateSubdirectory(".git");

			var fs = new FileSystem();
			var output = Path.Join(root.FullName, "out", "html");
			var logger = new TestLoggerFactory();
			await using var collector = new DiagnosticsCollector([]).StartAsync(ctx);
			var documentationFileSystem = DocumentationFileSystem.Resolve(
				fs.DirectoryInfo.New(Path.Join(repo.FullName, "docs")),
				new DocumentationScopeOptions { Inner = fs, Output = output }
			);
			var context = new BuildContext(collector, documentationFileSystem, TestHelpers.CreateConfigurationContext(fs))
			{
				SkipStaticAssetExtraction = true
			};
			var set = new DocumentationSet(context, logger, new TestCrossLinkResolver());
			var generator = new DocumentationGenerator(set, logger, markdownExporters: [new LlmMarkdownExporter()]);

			await generator.GenerateAll(ctx);
			await collector.StopAsync(ctx);

			File.Exists(Path.Join(output, $"rules/{ruleName}/index.html")).Should().BeTrue();
			var ruleMarkdown = await File.ReadAllTextAsync(Path.Join(output, $"rules/{ruleName}.md"), ctx);
			ruleMarkdown.Should().Contain("# Kernel Ring Buffer");
			var overviewMarkdown = await File.ReadAllTextAsync(Path.Join(output, "rules.md"), ctx);
			overviewMarkdown.Should().Contain("# Rules");
		}
		finally
		{
			root.Delete(recursive: true);
		}
	}

	private static void WriteFile(DirectoryInfo root, string relativePath, string content)
	{
		var path = Path.Join(root.FullName, relativePath);
		_ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllText(path, content);
	}
}
