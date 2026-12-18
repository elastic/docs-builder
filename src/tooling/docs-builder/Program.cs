// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Documentation.Builder;
using Documentation.Builder.Commands;
using Documentation.Builder.Commands.Assembler;
using Documentation.Builder.Commands.Codex;
using Documentation.Builder.Commands.ReleaseAutomation;
using Documentation.Builder.Middleware;
using Elastic.Documentation;
using Elastic.Documentation.Assembler.Building;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Isolated;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.ServiceDefaults;
using Elastic.Documentation.ServiceDefaults.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Nullean.Argh;
using Nullean.Argh.Hosting;
using Nullean.Entities.Argh;

// Pre-host fast path: run --help, --version, __schema, __completion directly and exit
// before the host (and its startup logs) are ever constructed.
await ArghApp.TryArghIntrinsicCommand(args);

var argh = GlobalCliOptions.TryParseArgh(args, out var cliOptions);
var builder = Host
	.CreateApplicationBuilder()
	.AddDocumentationServiceDefaults(cliOptions ?? new GlobalCliOptions(), (s, p) =>
	{
		_ = s.AddSingleton(AssemblyLoader.Create(p));
	})
	.AddDocumentationToolingDefaults()
	.AddDocumentationOpenTelemetry(new OtelRegistration("docs-builder")
	{
		Metrics = (_, m) => m.AddMeter(TelemetryConstants.AssemblerSyncInstrumentationName),
		Tracing = (_, t) => t.AddSource(TelemetryConstants.AssemblerSyncInstrumentationName),
	});

// cross-field rules for the option objects of a command: Argh checks them with its own and reports them as --flag messages
ArghConstraints.Register<IsolatedBuildOptions>();
ArghConstraints.Register<AssemblerBuildOptions>();

_ = builder.Services.AddArgh(args, app =>
{
	_ = app.UseGlobalOptions<GlobalCliOptions>();

	_ = app.UseMiddleware<InfoLoggerMiddleware>();
	_ = app.UseMiddleware<StopwatchMiddleware>();
	_ = app.UseMiddleware<CatchExceptionMiddleware>();
	_ = app.UseMiddleware<CheckForUpdatesMiddleware>();

	// `docs-builder build` as a named command AND root default (`docs-builder` with no sub-command).
	_ = app.MapAndRootAlias<IsolatedBuildCommand>();

	_ = app.Map<DiffCommand>();
	_ = app.Map<RefactorCommands>();
	_ = app.Map<ServeCommand>();
	_ = app.Map<IndexCommand>();
	_ = app.MapNamespace<ChangelogCommands>("changelog", g =>
	{
		_ = g.MapNamespace<ChangelogAddCommands>("add");
		_ = g.MapNamespace<ChangelogAdminCommands>("admin");
		_ = g.MapNamespace<ChangelogCiCommands>("ci", ci => ci.MapNamespace<ChangelogFileCommands>("changelog-file"));
	});

	// Hidden aliases for the old names, until the shared workflows and docs-internal-workflows use the new ones.
	_ = app.MapAlias("changelog gh-release", "release adhoc");
	_ = app.MapAlias("changelog note", "release note");
	_ = app.MapAlias("changelog bundle-amend", "release amend");
	_ = app.MapAlias("changelog upload", "changelog ci upload", ChangelogAliasRewrites.ArtifactTypeToPositional);
	_ = app.MapAlias("changelog validate-onboarding", "changelog admin validate-onboarding");
	_ = app.MapAlias("changelog scrubber-allowlist", "changelog ci scrubber-allowlist");
	_ = app.MapAlias("changelog backfill", "changelog admin backfill");
	_ = app.MapAlias("changelog github-comment", "changelog ci comment", ChangelogAliasRewrites.MetadataToPositional);
	_ = app.MapAlias("changelog evaluate-artifact", "changelog ci changelog-file read", ChangelogAliasRewrites.MetadataToPositional);
	_ = app.MapAlias("changelog github-decision", "changelog ci changelog-file record", ChangelogAliasRewrites.MetadataToPositional);

	_ = app.MapNamespace<ReleaseCommands>("release", g =>
	{
		_ = g.MapNamespace<UnifiedReleaseCommands>("unified");
		_ = g.MapNamespace<PreviewReleaseCommands>("preview");
		_ = g.Map<ServerlessReleaseCommand>();
	});
	_ = app.MapNamespace<InboundLinkCommands>("inbound-links");

	_ = app.MapNamespace<FakeCommands>("fake");

	_ = app.Map<AssembleOneShotCommand>();

	// assembler commands (assemble merged into assembler default)
	_ = app.MapNamespace<AssemblerCommands>("assembler", g =>
	{
		_ = g.MapNamespace<ContentSourceCommands>("content-source");
		_ = g.MapNamespace<DeployCommands>("deploy");
		_ = g.MapNamespace<BloomFilterCommands>("bloom-filter");
		_ = g.MapNamespace<NavigationCommands>("navigation");
		_ = g.MapNamespace<ConfigurationCommand>("config");
		_ = g.Map<AssemblerIndexCommand>();
		_ = g.Map<AssemblerAiEnrichCommand>();
		_ = g.Map<AssemblerSitemapCommand>();
	});

	// codex commands
	_ = app.MapNamespace<CodexCommands>("codex", g =>
	{
		_ = g.Map<CodexIndexCommand>();
		_ = g.Map<CodexUpdateRedirectsCommand>();
		_ = g.MapNamespace<CodexSyncCommand>("sync");
	});
});

using var host = builder.Build();
await host.RunAsync();
