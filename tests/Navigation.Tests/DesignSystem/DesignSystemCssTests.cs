// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Site.StyleGuide;

namespace Elastic.Documentation.Navigation.Tests.DesignSystem;

public static partial class DesignSystemFiles
{
	public static string SiteDirectory { get; } = Path.Join(
		Paths.GetSolutionDirectory()?.FullName ?? throw new InvalidOperationException("Solution directory not found"),
		"src",
		"Elastic.Documentation.Site"
	);

	public static IEnumerable<string> AllCss() =>
		Directory
			.EnumerateFiles(Path.Join(SiteDirectory, "Assets", "ds"), "*.css", SearchOption.AllDirectories)
			.Append(Path.Join(SiteDirectory, "Assets", "ds.css"))
			.Append(Path.Join(SiteDirectory, "Assets", "ds-guide.css"))
			.Append(Path.Join(SiteDirectory, "Assets", "tooltip.css"))
			.Concat(
				Directory.Exists(Path.Join(SiteDirectory, "Components"))
					? Directory.EnumerateFiles(Path.Join(SiteDirectory, "Components"), "*.css", SearchOption.AllDirectories)
					: []
			);

	// Raw values belong to the token and theme files; everything else must read tokens so a theme can restyle it.
	public static IEnumerable<string> ComponentCss() =>
		AllCss().Where(
			f => !f.Contains($"{Path.DirectorySeparatorChar}tokens{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
				!f.Contains($"{Path.DirectorySeparatorChar}themes{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
				!f.EndsWith("fonts.css", StringComparison.Ordinal)
		);

	public static string StripComments(string css) => CssComment().Replace(css, "");

	[GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex CssComment();
}

public partial class DesignSystemCssTests
{
	public static IEnumerable<string> TokenNames() => StyleGuideTokens.AllNames.Select(t => t.Name);

	public static IEnumerable<string> ComponentCssFiles() => DesignSystemFiles.ComponentCss();

	[Test]
	[MethodDataSource(nameof(TokenNames))]
	public void StyleGuideToken_IsDefinedInDesignSystemCss(string token)
	{
		var definitions = DesignSystemFiles
			.AllCss()
			.SelectMany(f => File.ReadAllLines(f))
			.Any(l => l.TrimStart().StartsWith($"{token}:", StringComparison.Ordinal));

		definitions.Should().BeTrue($"the style guide documents {token}, so a design-system CSS file must define it");
	}

	[Test]
	[MethodDataSource(nameof(ComponentCssFiles))]
	public void ComponentCss_ReadsTokensOnly(string file)
	{
		var css = DesignSystemFiles.StripComments(File.ReadAllText(file));

		HexColor().Matches(css).Select(m => m.Value).Should().BeEmpty($"{Path.GetFileName(file)} must use colour roles, not hex literals");
		ColorFunction()
			.Matches(css)
			.Select(m => m.Value)
			.Should()
			.BeEmpty($"{Path.GetFileName(file)} must use colour roles, not colour functions");
		// The injected masthead marks some of its own rules !important, and it is unlayered, so its restyling is the one place that must too.
		if (!file.EndsWith("elastic-nav.css", StringComparison.Ordinal))
			css.Should().NotContain("!important", $"{Path.GetFileName(file)} relies on layer order, not !important");
	}

	public static IEnumerable<string> AllCssFiles() => DesignSystemFiles.AllCss();

	// The system has three breakpoints (see Page width in the style guide); the elastic.co header ships its own at 1200.
	private static readonly HashSet<string> BreakpointWidths = ["760", "761", "860", "861", "1100", "1101"];

	[Test]
	[MethodDataSource(nameof(AllCssFiles))]
	public void Css_UsesOnlyTheSystemBreakpoints(string file)
	{
		if (file.EndsWith("elastic-nav.css", StringComparison.Ordinal))
			return;
		var css = DesignSystemFiles.StripComments(File.ReadAllText(file));

		MediaQuery()
			.Matches(css)
			.SelectMany(q => MediaWidth().Matches(q.Value))
			.Select(m => m.Groups[1].Value)
			.Where(w => !BreakpointWidths.Contains(w))
			.Should()
			.BeEmpty($"{Path.GetFileName(file)} may only use the 760, 860 and 1100 breakpoints");
	}

	// Container queries answer to a component's own width and are not breakpoints.
	[GeneratedRegex(@"@media[^{]*", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex MediaQuery();

	[GeneratedRegex(@"\((?:min|max)-width:\s*(\d+)px\)", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex MediaWidth();

	[Test]
	[MethodDataSource(nameof(AllCssFiles))]
	public void DesignSystemCss_DoesNotNeedNativeLightDark(string file)
	{
		var css = DesignSystemFiles.StripComments(File.ReadAllText(file));

		css.Should().NotContain(
			"light-dark(",
			"colour roles use the var(--ds-l) / var(--ds-d) toggle pair so they work in browsers without light-dark()"
		);
	}

	[Test]
	public void Theme_DeclaresRolesOnEveryPinnedElementSoNestedThemesWork()
	{
		var theme = File.ReadAllText(
			Path.Join(DesignSystemFiles.SiteDirectory, "Assets", "ds", "themes", "bold-minimal.css")
		).ReplaceLineEndings("\n");

		theme.Should().Contain(":root,\n[data-theme] {");
		theme.Should().Contain("[data-theme='dark']").And.Contain("[data-theme='light']").And.Contain("prefers-color-scheme: dark");
	}

	// The roles a component reads. A family that leaves one out would fall back to Bold's navy inside its own look.
	private static readonly string[] CoreRoles =
	[
		"--color-page",
		"--color-surface",
		"--color-surface-sunken",
		"--color-heading",
		"--color-text",
		"--color-text-muted",
		"--color-border",
		"--color-border-strong",
		"--color-border-control",
		"--color-accent",
		"--color-accent-hover",
		"--color-on-accent",
		"--color-accent-surface",
		"--color-accent-border",
		"--color-code-bg",
		"--color-focus-ring",
		"--gradient-wash",
		"--shadow-slab",
		"--shadow-slab-rest",
		"--radius-md"
	];

	[Test]
	[Arguments("aurora")]
	public void Family_RedeclaresEveryCoreRoleAndPinsTrueBlack(string family)
	{
		var css = File.ReadAllText(
			Path.Join(DesignSystemFiles.SiteDirectory, "Assets", "ds", "themes", $"{family}.css")
		).ReplaceLineEndings("\n");

		// The roles must be in the family's main rule, not only in its black or contrast overrides.
		var open = css.IndexOf($":root[data-family='{family}'],", StringComparison.Ordinal);
		open.Should().BeGreaterThan(-1);
		var close = css.IndexOf("\n}\n", open, StringComparison.Ordinal);
		close.Should().BeGreaterThan(open);
		var main = css[open..close];
		foreach (var role in CoreRoles)
			main.Should().Contain($"\t{role}:", $"{family}.css must define {role} in its main rule");
		css
			.Should()
			.Contain($"[data-family='{family}'][data-theme='black']")
			.And
			.Contain($"[data-family='{family}'][data-contrast='more']");
	}

	[Test]
	public void Families_AreImportedAfterTheBaseThemeSoTheyWin()
	{
		var css = File.ReadAllText(Path.Join(DesignSystemFiles.SiteDirectory, "Assets", "ds.css"));

		var bold = css.IndexOf("themes/bold-minimal.css", StringComparison.Ordinal);
		bold.Should().BeGreaterThan(-1);
		css.IndexOf("themes/aurora.css", StringComparison.Ordinal).Should().BeGreaterThan(bold);
	}

	private static string GlassCss() =>
		DesignSystemFiles.StripComments(
			File.ReadAllText(Path.Join(DesignSystemFiles.SiteDirectory, "Assets", "ds", "patterns", "glass.css"))
		);

	[Test]
	public void GlassControls_AreCheckedByTheTokenOnlyRule() =>
		DesignSystemFiles.ComponentCss().Should().Contain(f => f.EndsWith("glass.css", StringComparison.Ordinal));

	// A control's height is one of three tokens. What is left is a part of a control (the box of a check, the thumb of a switch, a mark).
	private static readonly string[] PartHeights =
	[
		"1.25rem",
		"1.5rem",
		"0.5rem",
		"1.625rem",
		"1.1875rem",
		"0.875rem",
		"0.9rem",
		"1rem",
		"2px",
		"100%",
		"0"
	];

	[Test]
	public void GlassControls_ReadTheControlHeightTokens()
	{
		var css = GlassCss();

		css.Should().Contain("var(--control-height-sm)").And.Contain("var(--control-height-md)").And.Contain("var(--control-height-lg)");
		MinOrHeight()
			.Matches(css)
			.Select(m => m.Groups[1].Value)
			.Where(
				v => !v.StartsWith("var(", StringComparison.Ordinal) && !v.StartsWith("calc(var(", StringComparison.Ordinal) &&
					!PartHeights.Contains(v)
			)
			.Should()
			.BeEmpty("a control height is --control-height-sm, -md or -lg, not a one-off");
	}

	[Test]
	public void GlassControls_FocusWithOneRingAndNoOneOffRings()
	{
		var css = GlassCss();

		RingShadow().Matches(css).Select(m => m.Value).Should().BeEmpty("a focus ring is --focus-ring, not a literal spread shadow");
		foreach (var rule in Rules()
			.Matches(css)
			.Select(m => m.Value)
			.Where(r => r.Contains(":focus-visible", StringComparison.Ordinal) || r.Contains(":focus-within", StringComparison.Ordinal)))
		{
			if (
				rule.Contains("::placeholder", StringComparison.Ordinal)
				|| rule.Contains("> svg", StringComparison.Ordinal)
				|| rule.Contains("segmented__input", StringComparison.Ordinal)
				|| rule.Contains("aria-selected", StringComparison.Ordinal)
			)
				continue;
			rule.Should().Contain("var(--focus-ring)", $"{rule[..Math.Min(80, rule.Length)].Trim()} must draw the shared focus ring");
		}
	}

	[Test]
	[Arguments(".agent-skill,")]
	[Arguments(".mermaid-container,")]
	[Arguments(".image__img,")]
	public void MarkdownPanels_TakeTheSurfaceRadius(string selector)
	{
		var rule = Rules()
			.Matches(GlassCss())
			.Select(m => m.Value)
			.First(r => r.Contains(selector, StringComparison.Ordinal) || r.Contains(selector.TrimEnd(','), StringComparison.Ordinal));

		rule.Should().Contain(
			"border-radius: var(--surface-radius)",
			$"{selector} is a panel, so its corners come from the surface role and not a one-off radius"
		);
	}

	[Test]
	[Arguments(".agent-skill-button")]
	[Arguments(".mermaid-btn")]
	[Arguments(".carousel__button")]
	public void MarkdownButtons_ReadTheControlRadius(string selector)
	{
		var rules = Rules().Matches(GlassCss()).Select(m => m.Value).Where(r => r.Contains(selector, StringComparison.Ordinal)).ToList();

		rules.Should().Contain(
			r => r.Contains("border-radius: var(--control-radius-", StringComparison.Ordinal),
			$"{selector} reads the control radius"
		);
	}

	[Test]
	[Arguments(".agent-skill-button")]
	[Arguments(".button-directive--primary a")]
	[Arguments(".button-directive--secondary a")]
	public void MarkdownButtons_SweepAndLiftLikeTheGuideButtons(string selector)
	{
		var rules = Rules().Matches(GlassCss()).Select(m => m.Value).Where(r => r.Contains(selector, StringComparison.Ordinal)).ToList();

		rules.Should().Contain(
			r => r.Contains("::before", StringComparison.Ordinal) && r.Contains("var(--glass-sheen)", StringComparison.Ordinal)
		);
		rules.Should().Contain(
			r => r.Contains("data-motion='full'", StringComparison.Ordinal) && r.Contains("translateY(-1px)", StringComparison.Ordinal)
		);
	}

	[Test]
	public void MotionTokens_AreZeroUnderReducedMotion()
	{
		var css = File.ReadAllText(Path.Join(DesignSystemFiles.SiteDirectory, "Assets", "ds", "tokens", "scales.css"));
		var media = css[css.IndexOf("@media (prefers-reduced-motion: reduce)", StringComparison.Ordinal)..];

		foreach (var token in new[] { "--motion-press", "--motion-lift", "--motion-slide", "--motion-sweep" })
		{
			media.Should().Contain($"{token}: 0ms;");
			css.Should().Contain(":root[data-motion='reduce'] {");
		}
	}

	[Test]
	public void ControlHeights_AreTwoTwoPointFiveAndThreeRem()
	{
		var css = File.ReadAllText(Path.Join(DesignSystemFiles.SiteDirectory, "Assets", "ds", "tokens", "scales.css"));

		css
			.Should()
			.Contain("--control-height-sm: 2rem;")
			.And
			.Contain("--control-height-md: 2.5rem;")
			.And
			.Contain("--control-height-lg: 3rem;");
	}

	[GeneratedRegex(@"(?<![\w-])(?:min-)?height:\s*([^;]+);", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex MinOrHeight();

	[GeneratedRegex(@"box-shadow:[^;]*\b0 0 0 \d+(?:\.\d+)?px", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex RingShadow();

	[GeneratedRegex(@"[^{}]+\{[^{}]*\}", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex Rules();

	[GeneratedRegex(@"(?<![\w&-])#[0-9a-fA-F]{3,8}\b", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex HexColor();

	[GeneratedRegex(@"\b(?:rgb|rgba|hsl|hsla|oklch|oklab|lab|lch)\(", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex ColorFunction();
}
