// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// Documentation-like text for a generated world, from small word lists and a seed: no package and no reflection, so it is AOT-safe,
/// and the same seed always gives the same text, whatever the order pages are generated in. Headings use letters, digits and spaces only,
/// so the anchor of a heading is its words joined by dashes.
/// </summary>
public static class FakeText
{
	private static readonly string[] Nouns =
	[
		"ingest pipeline",
		"index template",
		"data stream",
		"search template",
		"shard allocation",
		"snapshot repository",
		"cluster setting",
		"role mapping",
		"API key",
		"alias",
		"mapping",
		"analyzer",
		"tokenizer",
		"runtime field",
		"transform",
		"watcher",
		"connector",
		"agent policy",
		"fleet server",
		"dashboard",
		"visualization",
		"saved object",
		"space",
		"alert rule",
		"detection rule",
		"trace",
		"span",
		"metric",
		"log stream",
		"retention policy",
		"lifecycle policy",
		"node role",
		"query",
		"aggregation",
		"vector field",
		"inference endpoint",
		"synonym set",
		"tier",
		"backup",
		"audit log"
	];

	private static readonly string[] Verbs =
	[
		"Configure",
		"Create",
		"Manage",
		"Monitor",
		"Secure",
		"Migrate",
		"Troubleshoot",
		"Tune",
		"Query",
		"Automate",
		"Scale",
		"Restore",
		"Upgrade",
		"Inspect",
		"Customize",
		"Enable",
		"Disable",
		"Optimize",
		"Validate",
		"Debug"
	];

	private static readonly string[] Adjectives =
	[
		"custom",
		"default",
		"managed",
		"remote",
		"searchable",
		"frozen",
		"hot",
		"cold",
		"dedicated",
		"shared",
		"legacy",
		"external",
		"read only",
		"time based",
		"nested"
	];

	private static readonly string[] Sentences =
	[
		"Use the {noun} to control how data is stored and searched.",
		"The {noun} applies to every {noun2} that matches its pattern.",
		"Changes to the {noun} take effect the next time any {noun2} is created.",
		"If the {noun} is missing, the request fails with a clear error and no data is changed.",
		"You can combine the {adjective} {noun} with the {noun2} to keep results consistent.",
		"The {noun} is checked on every request, so keep it small and specific.",
		"For production use, review each {adjective} {noun} before you roll it out.",
		"Each {noun} has its own limits, which you can raise for the {adjective} {noun2}."
	];

	private static readonly string[] Languages = ["yaml", "json", "console"];

	/// <summary>The title of page <paramref name="page"/> of <paramref name="product"/>: <c>Configure the ingest pipeline</c>.</summary>
	public static string PageTitle(int seed, string product, int page) => Titled(RandomFor(seed, product, page, -1));

	/// <summary>
	/// The headings of the sections of a page. They differ from each other, so every section has an anchor of its own, and the same
	/// call always gives the same headings.
	/// </summary>
	public static IReadOnlyList<string> SectionHeadings(int seed, string product, int page, int sections)
	{
		var random = RandomFor(seed, product, page, 0);
		var headings = new List<string>();
		while (headings.Count < sections)
		{
			var heading = Titled(random);
			if (!headings.Contains(heading, StringComparer.Ordinal))
				headings.Add(heading);
		}
		return headings;
	}

	/// <summary>The anchor of <paramref name="heading"/>, as the link index records it.</summary>
	public static string Anchor(string heading) =>
		string.Join('-', heading.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

	/// <summary>The anchor of section <paramref name="section"/> (1-based) of a generated page: what a link to that heading uses.</summary>
	public static string SectionAnchor(int seed, string product, int page, int section, int sections) =>
		Anchor(SectionHeadings(seed, product, page, sections)[section - 1]);

	/// <summary>Body text for one section: a paragraph, and now and then a list, a note or a code block.</summary>
	public static string SectionBody(int seed, string product, int page, int section)
	{
		var random = RandomFor(seed, product, page, section);
		var body = new StringBuilder(Paragraph(random));
		switch (random.Next(5))
		{
			case 0:
				_ = body.Append("\n\n").Append(Bullets(random));
				break;
			case 1:
				_ = body.Append("\n\n:::{note}\n").Append(Sentence(random)).Append("\n:::");
				break;
			case 2:
				_ = body.Append("\n\n").Append(CodeBlock(random));
				break;
		}
		return body.ToString();
	}

	/// <summary>The display name of the <paramref name="index"/>-th generated product: <c>Elastic Alias</c>, then <c>Elastic Alias 2</c> once the nouns run out.</summary>
	public static string ProductName(int index)
	{
		var noun = Nouns[index % Nouns.Length];
		var round = index / Nouns.Length;
		return $"Elastic {char.ToUpperInvariant(noun[0])}{noun[1..]}{(round > 0 ? $" {round + 1}" : string.Empty)}";
	}

	private static string Titled(Random random)
	{
		var noun = Pick(random, Nouns);
		var title = random.Next(3) switch
		{
			0 => $"{Pick(random, Verbs)} the {noun}",
			1 => $"{Pick(random, Verbs)} the {Pick(random, Adjectives)} {noun}",
			_ => $"{Pick(random, Verbs)} {Plural(noun)}"
		};
		return title;
	}

	private static string Paragraph(Random random) =>
		string.Join(' ', Enumerable.Range(0, random.Next(2, 4)).Select(_ => Sentence(random)));

	private static string Sentence(Random random) =>
		Pick(random, Sentences)
			.Replace("{noun2}", Pick(random, Nouns), StringComparison.Ordinal)
			.Replace("{noun}", Pick(random, Nouns), StringComparison.Ordinal)
			.Replace("{adjective}", Pick(random, Adjectives), StringComparison.Ordinal);

	private static string Bullets(Random random) =>
		string.Join(
			'\n',
			Enumerable.Range(0, random.Next(2, 5)).Select(
				_ => $"* {char.ToUpperInvariant(Pick(random, Nouns)[0])}{Pick(random, Nouns)[1..]} and its limits."
			)
		);

	private static string CodeBlock(Random random)
	{
		var language = Pick(random, Languages);
		var name = Pick(random, Nouns).Replace(' ', '_');
		var body = language switch
		{
			"yaml" => $"{name}:\n  enabled: true\n  size: {random.Next(1, 100)}",
			"json" => $"{{\n  \"{name}\": {{ \"enabled\": true, \"size\": {random.Next(1, 100)} }}\n}}",
			_ => $"GET /_{name}/_search\n{{\n  \"size\": {random.Next(1, 100)}\n}}"
		};
		return $"```{language}\n{body}\n```";
	}

	private static string Plural(string noun) => noun.EndsWith('s') ? noun : $"{noun}s";

	private static string Pick(Random random, string[] words) => words[random.Next(words.Length)];

	/// <summary>A generator for one place in a world, from an FNV-1a hash of what identifies it: <see cref="string.GetHashCode()"/> differs between runs.</summary>
	internal static Random RandomFor(int seed, string product, int page, int part)
	{
		var hash = 2166136261u;
		foreach (var c in string.Create(CultureInfo.InvariantCulture, $"{seed}/{product}/{page}/{part}"))
			hash = (hash ^ c) * 16777619u;
		return new Random((int)hash);
	}
}
