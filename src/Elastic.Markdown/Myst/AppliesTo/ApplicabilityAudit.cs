// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using System.Text.Json.Serialization;
using Elastic.Documentation;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Versions;
using Elastic.Markdown.IO;
using Elastic.Markdown.Myst.Directives;
using Elastic.Markdown.Myst.Directives.AppliesSwitch;
using Elastic.Markdown.Myst.Directives.AppliesTo;
using Elastic.Markdown.Myst.Directives.Include;
using Elastic.Markdown.Myst.Roles.AppliesTo;
using Markdig.Extensions.Yaml;
using Markdig.Syntax;

namespace Elastic.Markdown.Myst.AppliesTo;

public sealed record ApplicabilityAuditClause(string Scope, string Lifecycle, string? Version)
{
	public string? Minimum { get; init; }
	public string? Maximum { get; init; }
}

public sealed record ApplicabilityAuditListItem(int Line, string Text, IReadOnlyList<string> ScopeCues, bool Tagged);

public sealed record ApplicabilityAuditEntry
{
	public required string ContentSha { get; init; }
	public required string File { get; init; }
	public required string Page { get; init; }
	public required int Line { get; init; }
	public required string Kind { get; init; }
	public required string OriginalTag { get; init; }
	public required IReadOnlyList<ApplicabilityAuditClause> EnclosingScope { get; init; }
	public required IReadOnlyList<ApplicabilityAuditClause> LocalScope { get; init; }
	public required IReadOnlyList<ApplicabilityAuditClause> ProposedInterpretation { get; init; }
	public required IReadOnlyList<string> Evidence { get; init; }
	public required IReadOnlyList<string> Context { get; init; }

	[JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
	public IReadOnlyList<ApplicabilityAuditListItem>? ListItems { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
[JsonSerializable(typeof(ApplicabilityAuditEntry))]
internal sealed partial class ApplicabilityAuditJsonContext : JsonSerializerContext;

internal sealed record ApplicabilityAuditContext(BuildContext Build, string ContentSha);

public static partial class ApplicabilityAudit
{
	private sealed record Source(string File, string[] Lines);

	private sealed record Page(string ContentSha, string Path, ResolvedApplicability? Scope, BuildContext Build);

	private sealed record Tag(int Line, string Kind, string Text, ApplicabilityScope? Scope);

	public static string? OutputPath =>
		FeatureFlags.AppliesToV2Enabled ? Environment.GetEnvironmentVariable("APPLIES_TO_AUDIT_PATH") : null;

	public static async Task WriteAsync(DocumentationSet set, string reportPath, Cancel ctx)
	{
		await set.ResolveDirectoryTree(ctx);
		var build = set.Context;
		var checkout = build.FileSystem.Paths.CheckoutDirectory.FullName;
		var contentSha = await ApplicabilityPageChange.ReadHeadAsync(checkout, ctx)
			?? (build.BuildType == BuildType.Assembler ? build.Git.Ref : "unavailable");
		var context = new ApplicabilityAuditContext(build, contentSha);
		var fullPath = Path.GetFullPath(reportPath);
		_ = Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
		var temporary = $"{fullPath}.{Guid.NewGuid():N}.tmp";
		try
		{
			await using (var writer = new StreamWriter(temporary))
			{
				var files = set.Files.Values.OfType<MarkdownFile>().OrderBy(f => f.RelativePath, StringComparer.Ordinal);
				foreach (var file in files)
				{
					ctx.ThrowIfCancellationRequested();
					if (!file.SourceFile.Exists)
						continue;
					var document = await file.ParseFullAsync(set.TryFindDocumentByRelativePath, ctx);
					foreach (var entry in await InspectPageAsync(file, document, context, ctx))
					{
						var json = JsonSerializer.Serialize(entry, ApplicabilityAuditJsonContext.Default.ApplicabilityAuditEntry);
						await writer.WriteLineAsync(json.AsMemory(), ctx);
					}
				}
			}
			File.Move(temporary, fullPath, overwrite: true);
		}
		finally
		{
			File.Delete(temporary);
		}
	}

	internal static async Task<IReadOnlyList<ApplicabilityAuditEntry>> InspectPageAsync(
		MarkdownFile file,
		MarkdownDocument document,
		ApplicabilityAuditContext context,
		Cancel ctx
	)
	{
		var path = file.RelativePath.Replace('\\', '/');
		var lines = await file.SourceFile.FileSystem.File.ReadAllLinesAsync(file.FilePath, ctx);
		var page = new Page(context.ContentSha, path, ApplicabilityScopeResolver.GetScope(document)?.Local, context.Build);
		var source = new Source(path, lines);
		var includePaths = new HashSet<string>(StringComparer.Ordinal) { file.FilePath };
		var entries = new List<ApplicabilityAuditEntry>();
		foreach (var tag in Tags(document, lines, isPage: true))
			entries.Add(Entry(page, source, tag));
		entries.AddRange(AlternativeLists(document, page, source));
		foreach (var include in document.Descendants<IncludeBlock>())
			await CollectIncludeAsync(page, include, includePaths, entries, InAppliesSwitch(include), ctx);
		return entries.OrderBy(e => e.File, StringComparer.Ordinal).ThenBy(e => e.Line).ToArray();
	}

	private static async Task CollectIncludeAsync(
		Page page,
		IncludeBlock include,
		HashSet<string> includePaths,
		List<ApplicabilityAuditEntry> entries,
		bool insideSwitch,
		Cancel ctx
	)
	{
		if (!include.Found || include.Literal || include.IncludePath is not { } path || !includePaths.Add(path))
			return;
		try
		{
			var document = include.ParseSnippet();
			var lines = await page.Build.ReadFileSystem.File.ReadAllLinesAsync(path, ctx);
			var relative = Path.GetRelativePath(page.Build.DocumentationSourceDirectory.FullName, path).Replace('\\', '/');
			var source = new Source(relative, lines);
			foreach (var tag in Tags(document, lines, isPage: false))
				entries.Add(Entry(page, source, tag));
			if (!insideSwitch)
				entries.AddRange(AlternativeLists(document, page, source));
			foreach (var nested in document.Descendants<IncludeBlock>())
				await CollectIncludeAsync(page, nested, includePaths, entries, insideSwitch || InAppliesSwitch(nested), ctx);
		}
		finally
		{
			_ = includePaths.Remove(path);
		}
	}

	private static IEnumerable<Tag> Tags(MarkdownDocument document, string[] lines, bool isPage)
	{
		if (isPage && document.FirstOrDefault() is YamlFrontMatterBlock && FindFrontmatterTag(lines) is { } frontmatter)
			yield return new Tag(frontmatter.Line, "frontmatter", frontmatter.Text, ApplicabilityScopeResolver.GetScope(document));
		foreach (var obj in document.Descendants<MarkdownObject>())
		{
			var scope = ApplicabilityScopeResolver.GetScope(obj);
			switch (obj)
			{
				case AppliesToDirective directive:
					yield return new Tag(directive.Line, "section", directive.Lines.ToSlice().ToString(), scope);
					break;
				case AppliesItemBlock { AppliesToDefinition: { } source } item:
					yield return new Tag(item.Line, "switch-item", source, scope);
					break;
				case DirectiveBlock block when obj is IBlockAppliesTo { AppliesToDefinition: { } source }:
					var line = FindOptionLine(lines, block.Line);
					yield return new Tag(line, "directive-option", line == block.Line ? source : lines[line].TrimStart(), scope);
					break;
				case AppliesToRole role:
					yield return new Tag(role.Line, "inline", InlineText(lines, role), scope);
					break;
			}
		}
	}

	internal static (int Line, string Text)? FindFrontmatterTag(string[] lines)
	{
		if (lines.Length == 0 || lines[0].TrimStart('\uFEFF').Trim() != "---")
			return null;
		for (var i = 1; i < lines.Length && lines[i].Trim() is not ("---" or "..."); i++)
		{
			if (!IsFrontmatterKey(lines[i]))
				continue;
			var end = i + 1;
			while (end < lines.Length && IsFrontmatterValueLine(lines[end]))
				end++;
			return (i, string.Join('\n', lines[i..end]).TrimEnd());
		}
		return null;
	}

	private static bool IsFrontmatterKey(string line)
	{
		var separator = line.IndexOf(':');
		return separator > 0 && line.AsSpan(0, separator).TrimEnd() is "applies_to" or "'applies_to'" or "\"applies_to\"";
	}

	private static bool IsFrontmatterValueLine(string line) =>
		string.IsNullOrWhiteSpace(line)
			|| char.IsWhiteSpace(line[0])
			|| line.StartsWith("- ", StringComparison.Ordinal)
			|| line.StartsWith('#');

	private static int FindOptionLine(string[] lines, int openingLine)
	{
		for (var i = openingLine + 1; i < lines.Length; i++)
		{
			var line = lines[i].TrimStart();
			if (line.StartsWith(":applies_to:", StringComparison.Ordinal))
				return i;
			if (!line.StartsWith(':'))
				break;
		}
		return openingLine;
	}

	private static string InlineText(string[] lines, AppliesToRole role)
	{
		if (role.Line >= 0 && role.Line < lines.Length)
		{
			var line = lines[role.Line];
			if (
				role.Column >= 0
				&& role.Column + role.Role.Length + 1 < line.Length
				&& line.AsSpan(role.Column).StartsWith(role.Role, StringComparison.Ordinal)
			)
			{
				var closing = line.IndexOf('`', role.Column + role.Role.Length + 1);
				if (closing >= 0)
					return line.Substring(role.Column, closing - role.Column + 1);
			}
		}
		return $"{role.Role}`{role.Content}`";
	}

	private static ApplicabilityAuditEntry Entry(Page page, Source source, Tag tag)
	{
		var enclosing = Describe(tag.Scope?.Enclosing, null);
		var local = Describe(tag.Scope?.Local, tag.Scope?.Source);
		var effective = Describe(tag.Scope?.Effective, tag.Scope?.Source);
		return new ApplicabilityAuditEntry
		{
			ContentSha = page.ContentSha,
			File = source.File,
			Page = page.Path,
			Line = tag.Line + 1,
			Kind = tag.Kind,
			OriginalTag = tag.Text,
			EnclosingScope = enclosing,
			LocalScope = local,
			ProposedInterpretation = effective,
			Evidence = GetEvidence(page, source, tag, local, effective),
			Context = source.Lines.Skip(Math.Max(0, tag.Line - 1)).Take(3).ToArray()
		};
	}

	private static IReadOnlyList<string> GetEvidence(
		Page page,
		Source source,
		Tag tag,
		IReadOnlyList<ApplicabilityAuditClause> local,
		IReadOnlyList<ApplicabilityAuditClause> effective
	)
	{
		var evidence = new List<string>();
		var scope = tag.Scope?.Local;
		if (scope is null || local.Count == 0)
			evidence.Add("tag-needs-interpretation");
		if (tag.Kind == "frontmatter")
		{
			if (scope is { Numbered: not null, ExplicitServerless: false })
				evidence.Add("page-missing-serverless");
			if (scope is { IsNewSyntax: false } && tag.Scope?.Source is { Stack: null, Deployment: not null })
				evidence.Add("legacy-deployment-page-subject-review");
		}
		else if (scope is { ExplicitServerless: true } && page.Scope?.ExplicitServerless != true && local.Any(IsPositiveProject))
			evidence.Add("body-serverless-outside-frontmatter");
		if (scope is { IsNewSyntax: false } && tag.Scope?.Source is { } legacy && HasSparseList(legacy))
			evidence.Add("legacy-sparse-list");
		if (tag.Scope?.Enclosing is not null && local.Any(row => !IsExclusion(row) && !effective.Contains(row)))
			evidence.Add("child-scope-narrowed-by-ancestor");
		if (!string.Equals(source.File, page.Path, StringComparison.Ordinal))
			evidence.Add("included-tag");
		if (tag.Kind == "switch-item")
			evidence.Add("switch-alternative");
		return evidence;
	}

	private static bool IsPositiveProject(ApplicabilityAuditClause entry) =>
		entry.Scope.StartsWith("serverless.", StringComparison.Ordinal) && !IsExclusion(entry);

	private static bool IsExclusion(ApplicabilityAuditClause entry) => entry.Lifecycle is "unavailable" or "removed" or "discontinued";

	private static bool HasSparseList(ApplicableTo source) =>
		(source.Serverless is not null && Projects(source.Serverless).Count(p => p.History is not null) is > 0 and < 4)
			|| (source.Deployment is not null && Deployments(source.Deployment).Count(p => p.History is not null) is > 0 and < 4);

	private static IReadOnlyList<ApplicabilityAuditClause> Describe(ResolvedApplicability? scope, ApplicableTo? authored)
	{
		if (scope is null)
			return [];
		var result = new List<ApplicabilityAuditClause>();
		AddHistory(result, "stack", scope.Numbered, broadStack: scope.IsNewSyntax);
		if (scope.Projects is { } projects)
			foreach (var (key, history) in Projects(projects))
				AddHistory(result, key, history);
		if (scope.Deployments is { } deployments)
			foreach (var (key, history) in Deployments(deployments))
				AddHistory(result, key, history);
		foreach (var (key, history) in scope.Orchestration.OrderBy(o => o.Key, StringComparer.Ordinal))
			AddHistory(result, $"orchestration.{key}", history);
		if (authored is not null)
			result.AddRange(
				authored
					.ToAppliesTo()
					.Where(a => a.Type == "product")
					.Select(a => new ApplicabilityAuditClause($"product.{a.SubType}", a.Lifecycle, a.Version))
			);
		return result;
	}

	private static (string Key, AppliesCollection? History)[] Projects(ServerlessProjectApplicability projects) =>
		[
			("serverless.elasticsearch", projects.Elasticsearch),
			("serverless.observability", projects.Observability),
			("serverless.security", projects.Security),
			("serverless.vectordb", projects.VectorDatabase)
		];

	private static (string Key, AppliesCollection? History)[] Deployments(DeploymentApplicability deployment) =>
		[
			("deployment.ech", deployment.Ess),
			("deployment.ece", deployment.Ece),
			("deployment.eck", deployment.Eck),
			("deployment.self", deployment.Self)
		];

	private static void AddHistory(List<ApplicabilityAuditClause> entries, string key, AppliesCollection? history, bool broadStack = false)
	{
		if (history is null)
			return;
		entries.AddRange(
			history.Select(
				a => new ApplicabilityAuditClause(key, ApplicableTo.LifecycleName(a.Lifecycle), AuditVersion(a.Version, broadStack))
				{
					Minimum = a.Version is AllVersionsSpec ? null : a.Version?.Min.ToString(),
					Maximum = a.Version?.Max?.ToString()
				}
			)
		);
	}

	private static string? AuditVersion(VersionSpec? version, bool broadStack) =>
		broadStack && version is AllVersionsSpec ? "<9.0+" : version?.ToString();
}
