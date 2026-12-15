// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text.Json;

namespace Elastic.Changelog.Evaluation;

/// <summary>
/// The parts of a <c>pull_request</c> webhook payload that the release notes checks need.
/// GitHub Actions writes the payload to the file that <c>GITHUB_EVENT_PATH</c> names.
/// </summary>
public sealed record GithubPullRequestEvent
{
	public required int Number { get; init; }
	public required string Action { get; init; }
	public required string Title { get; init; }
	public string? Body { get; init; }
	public required string[] Labels { get; init; }
	public required string HeadRef { get; init; }
	public required string HeadSha { get; init; }
	public string? HeadRepo { get; init; }
	public string? BaseRepo { get; init; }
	public bool MaintainerCanModify { get; init; }

	/// <summary>True when an <c>edited</c> event changed the title.</summary>
	public bool TitleChanged { get; init; }

	/// <summary>True when an <c>edited</c> event changed the body.</summary>
	public bool BodyChanged { get; init; }

	public bool IsFork =>
		!string.IsNullOrEmpty(HeadRepo)
			&& !string.IsNullOrEmpty(BaseRepo)
			&& !string.Equals(HeadRepo, BaseRepo, StringComparison.OrdinalIgnoreCase);

	/// <summary>Reads the payload at <paramref name="path"/>. Returns null when the file is missing, is not JSON, or holds no pull request.</summary>
	public static GithubPullRequestEvent? TryRead(IFileSystem fileSystem, string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !fileSystem.File.Exists(path))
			return null;

		try
		{
			using var document = JsonDocument.Parse(fileSystem.File.ReadAllText(path));
			return Parse(document.RootElement);
		}
		catch (JsonException)
		{
			return null;
		}
		catch (IOException)
		{
			return null;
		}
	}

	private static GithubPullRequestEvent? Parse(JsonElement root)
	{
		if (!root.TryGetProperty("pull_request", out var pr) || pr.ValueKind != JsonValueKind.Object)
			return null;

		var head = Child(pr, "head");
		return new GithubPullRequestEvent
		{
			Number = pr.TryGetProperty("number", out var n) && n.TryGetInt32(out var number) ? number : 0,
			Action = Text(root, "action") ?? string.Empty,
			Title = Text(pr, "title") ?? string.Empty,
			Body = Text(pr, "body"),
			Labels = ReadLabels(pr),
			HeadRef = Text(head, "ref") ?? string.Empty,
			HeadSha = Text(head, "sha") ?? string.Empty,
			HeadRepo = Text(Child(head, "repo"), "full_name"),
			BaseRepo = Text(Child(Child(pr, "base"), "repo"), "full_name"),
			MaintainerCanModify = pr.TryGetProperty("maintainer_can_modify", out var m) && m.ValueKind == JsonValueKind.True,
			TitleChanged = Has(Child(root, "changes"), "title"),
			BodyChanged = Has(Child(root, "changes"), "body")
		};
	}

	private static string[] ReadLabels(JsonElement pr)
	{
		if (!pr.TryGetProperty("labels", out var labels) || labels.ValueKind != JsonValueKind.Array)
			return [];
		return [.. labels.EnumerateArray().Select(l => Text(l, "name")).OfType<string>()];
	}

	private static JsonElement Child(JsonElement parent, string name) =>
		parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var child) ? child : default;

	private static bool Has(JsonElement parent, string name) =>
		parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out _);

	private static string? Text(JsonElement parent, string name) =>
		parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
			? value.GetString()
			: null;
}
