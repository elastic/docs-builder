// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.Versions;

namespace Elastic.Documentation.Isolated;

/// <summary>
/// The page of the preview site that lists the pull requests whose labels put their release note in the wrong place, by product,
/// release and problem, with the labels that fix each. A pull request of a private repository is named by repository and number only.
/// When the preview contains breaking changes, the page says so first and links to the version pages that list them.
/// </summary>
internal static class UnifiedReleaseNotesDiagnosticsPage
{
	public const string FileName = "diagnostics.md";

	private const int MaxLabelsShown = 12;

	private static readonly (PreviewProblemKind Kind, string Title, string Effect, bool Open)[] Kinds =
	[
		(PreviewProblemKind.MissingProductLabel, "No product label", "The release note shows under the product of its bundle, which may not be its product.", true),
		(PreviewProblemKind.MissingAreaLabel, "No area label", "The release note has no area.", true),
		(PreviewProblemKind.MissingBreakingImpactAction, "No Impact or Action on a breaking change", "The release note will ship without telling readers who is affected or what to do.", true),
		(PreviewProblemKind.MissingTypeLabel, "No type label", "The release note shows under Other changes.", false),
		(PreviewProblemKind.MissingDeprecationImpactAction, "No Impact or Action on a deprecation", "The release note will ship without telling readers who is affected or what to do.", false)
	];

	public static string Generate(
		IReadOnlyList<ProductVersions> products,
		IReadOnlyList<PreviewProblem> problems,
		IReadOnlyList<BreakingChangeNotice>? breakingChanges = null
	)
	{
		var names = products.ToDictionary(p => p.Product.Id, p => p.Product.DisplayName, StringComparer.Ordinal);
		var count = problems.Select(p => (p.Owner, p.Repo, p.Number)).Distinct().Count();
		var sb = new StringBuilder();
		_ = sb
			.AppendLine("---")
			.AppendLine("navigation_title: Diagnostics")
			.AppendLine("---")
			.AppendLine()
			.AppendLine("# Release notes diagnostics")
			.AppendLine();
		AppendBreakingChanges(sb, names, breakingChanges);
		_ = sb
			.AppendLine(
				"This page lists the pull requests whose release notes need a label, or whose breaking change or deprecation is missing Impact or Action."
			)
			.AppendLine("A pull request without a product label may show under the wrong product. One without an area label has no area.")
			.AppendLine(
				"One without a type label shows under Other changes. A breaking change or deprecation without Impact or Action will ship without telling readers who is affected or what to do. Add the label or the fields, and the next hourly rebuild of this site picks it up."
			)
			.AppendLine();

		AppendLabelStatus(sb, count);
		AppendSections(sb, names, problems, breakingChanges);
		return sb.ToString().ReplaceLineEndings("\n");
	}

	private static void AppendLabelStatus(StringBuilder sb, int count)
	{
		if (count == 0)
		{
			_ = sb.AppendLine("**No pull request has a problem right now.** There is nothing to fix.").AppendLine();
			return;
		}

		_ = sb
			.AppendLine(CultureInfo.InvariantCulture, $"{Plural(count)}. They are listed below, by product and release.")
			.AppendLine()
			.AppendLine(":::{note}")
			.AppendLine("A pull request of a private repository is named by repository and number, without a link or a title.")
			.AppendLine(":::")
			.AppendLine();
	}

	private static void AppendBreakingChanges(
		StringBuilder sb,
		Dictionary<string, string> names,
		IReadOnlyList<BreakingChangeNotice>? notices
	)
	{
		if (notices is not { Count: > 0 })
			return;

		_ = sb
			.AppendLine(":::{important}")
			.AppendLine("These unreleased versions include breaking changes that are not in the last shipped release.")
			.AppendLine();
		foreach (var notice in notices)
		{
			var productName = names.GetValueOrDefault(notice.ProductId, notice.ProductId);
			var title = $"{productName} {UnifiedReleaseNotesDocset.VersionTitle(notice.Version)} breaking changes";
			var href = $"{notice.ProductId}/{notice.Version}/breaking-changes.md";
			_ = sb.AppendLine(CultureInfo.InvariantCulture, $"- [{Escape(title)}]({href}) ({notice.Count})");
		}

		_ = sb.AppendLine(":::").AppendLine();
	}

	private static void AppendSections(
		StringBuilder sb,
		Dictionary<string, string> names,
		IReadOnlyList<PreviewProblem> problems,
		IReadOnlyList<BreakingChangeNotice>? notices
	)
	{
		var byProduct = problems.ToLookup(p => p.Product, StringComparer.OrdinalIgnoreCase);
		var noticeByRelease = (notices ?? []).ToLookup(n => (Product: n.ProductId, n.Version), n => n, ReleaseKeyComparer.Instance);
		var productIds = byProduct
			.Select(g => g.Key)
			.Concat((notices ?? []).Select(n => n.ProductId))
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.Order(StringComparer.Ordinal)
			.ToList();
		foreach (var productId in productIds)
		{
			var productName = names.GetValueOrDefault(productId, productId);
			_ = sb.AppendLine(CultureInfo.InvariantCulture, $"## {Escape(productName)}").AppendLine();
			var ofProduct = byProduct[productId].ToList();
			var versions = ofProduct
				.Select(p => p.Release)
				.Concat(
					(notices ?? []).Where(n => n.ProductId.Equals(productId, StringComparison.OrdinalIgnoreCase)).Select(n => n.Version)
				)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.OrderByDescending(VersionOrDate.Parse);
			foreach (var version in versions)
			{
				var ofRelease = ofProduct.Where(p => p.Release.Equals(version, StringComparison.OrdinalIgnoreCase)).ToList();
				AppendRelease(
					sb,
					new ReleaseSection(productName, version, ofRelease, noticeByRelease[(productId, version)].FirstOrDefault())
				);
			}
		}
	}

	private sealed record ReleaseSection(string ProductName, string Version, List<PreviewProblem> Problems, BreakingChangeNotice? Notice);

	private static void AppendRelease(StringBuilder sb, ReleaseSection section)
	{
		_ = sb.AppendLine(
			CultureInfo.InvariantCulture,
			$"### {Escape(section.ProductName)} {Escape(UnifiedReleaseNotesDocset.VersionTitle(section.Version))}"
		).AppendLine();
		if (section.Notice is not null)
			_ = sb.AppendLine(Callout(section.Notice)).AppendLine();
		foreach (var (kind, title, effect, open) in Kinds)
		{
			var ofKind = section.Problems.Where(p => p.Kind == kind).ToList();
			if (ofKind.Count == 0)
				continue;

			_ = sb.AppendLine(CultureInfo.InvariantCulture, $":::{{dropdown}} {title} ({ofKind.Count})");
			if (open)
				_ = sb.AppendLine(":open:");
			_ = sb.AppendLine().AppendLine(effect).AppendLine();

			// A product and release can hold pull requests of several repositories, and each repository maps its own labels.
			var repositories = ofKind
				.GroupBy(p => (p.Owner, p.Repo))
				.OrderBy(g => g.Key.Owner, StringComparer.Ordinal)
				.ThenBy(g => g.Key.Repo, StringComparer.Ordinal)
				.ToList();
			foreach (var repository in repositories)
			{
				if (repositories.Count > 1)
					_ = sb.AppendLine(
						CultureInfo.InvariantCulture,
						$"**{Escape($"{repository.Key.Owner}/{repository.Key.Repo}".TrimStart('/'))}**"
					).AppendLine();
				if (LabelsOf(repository.ToList()) is { Length: > 0 } labels)
					_ = sb.AppendLine(labels).AppendLine();
				foreach (var problem in repository)
					_ = sb.AppendLine(Line(problem));
				_ = sb.AppendLine();
			}

			_ = sb.AppendLine(":::").AppendLine();
		}
	}

	private static string LabelsOf(List<PreviewProblem> problems)
	{
		var labels = (problems.Select(p => p.Labels).FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? string.Empty).Split(
			',',
			StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
		);
		if (labels.Length == 0)
			return string.Empty;

		var shown = string.Join(
			", ",
			labels.Take(MaxLabelsShown).Select(l => $"`{l.Replace("`", string.Empty, StringComparison.Ordinal)}`")
		);
		var more = labels.Length > MaxLabelsShown
			? $", and {labels.Length - MaxLabelsShown} more in the `changelog.yml` of the repository"
			: string.Empty;
		return $"Add one of these labels: {shown}{more}.";
	}

	private static string Line(PreviewProblem problem)
	{
		var name = $"{problem.Owner}/{problem.Repo}#{problem.Number}".TrimStart('/');
		if (problem.Url is null)
			return $"- `{(problem.Owner.Length == 0 ? $"#{problem.Number}" : name)}`";

		return $"- [{Escape(name)}]({problem.Url}) {Escape(problem.Title ?? string.Empty)}".TrimEnd();
	}

	private static string Callout(BreakingChangeNotice notice)
	{
		var href = $"{notice.ProductId}/{notice.Version}/breaking-changes.md";
		var count = notice.Count == 1 ? "1 breaking change" : $"{notice.Count} breaking changes";
		var verb = notice.Count == 1 ? "that is" : "that are";
		return $"This version has {count} {verb} not in the last shipped release. [See them]({href}).";
	}

	private static string Plural(int count) => count == 1 ? "1 pull request has a problem" : $"{count} pull requests have a problem";

	private sealed class ReleaseKeyComparer : IEqualityComparer<(string Product, string Version)>
	{
		public static readonly ReleaseKeyComparer Instance = new();

		public bool Equals((string Product, string Version) x, (string Product, string Version) y) =>
			x.Product.Equals(y.Product, StringComparison.OrdinalIgnoreCase)
				&& x.Version.Equals(y.Version, StringComparison.OrdinalIgnoreCase);

		public int GetHashCode((string Product, string Version) obj) =>
			HashCode.Combine(
				StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Product),
				StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Version)
			);
	}

	/// <summary>
	/// Backslash-escapes the characters that change the structure of a line of Markdown, and the colon and at sign that make a URL or an
	/// address a link. A title comes from GitHub, so it is text.
	/// </summary>
	internal static string Escape(string text)
	{
		var sb = new StringBuilder(text.Length);
		foreach (var c in text.ReplaceLineEndings(" "))
		{
			if ("\\`*_{}[]<>()#|!~&:@^=+".Contains(c, StringComparison.Ordinal))
				_ = sb.Append('\\');
			_ = sb.Append(c);
		}

		return sb.ToString();
	}
}
