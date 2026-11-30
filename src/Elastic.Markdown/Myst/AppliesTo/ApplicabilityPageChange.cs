// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.ComponentModel;
using System.Diagnostics;

namespace Elastic.Markdown.Myst.AppliesTo;

internal sealed record ApplicabilityBaseline(string? Reference, string Checkout);

internal static class ApplicabilityPageChange
{
	public static async Task<string?> ReadHeadAsync(string checkout, Cancel ctx) =>
		(await ReadGitAsync(checkout, ["rev-parse", "--verify", "HEAD"], ctx))?.Trim();

	public static async Task<bool> HasChangedAsync(ApplicabilityBaseline baseline, string file, string tag, Cancel ctx)
	{
		if (string.IsNullOrWhiteSpace(baseline.Reference))
			return false;
		var checkout = baseline.Checkout;
		var relativePath = Path.GetRelativePath(checkout, file).Replace('\\', '/');
		if (relativePath.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relativePath))
			return false;
		var tree = await ReadGitAsync(checkout, ["rev-parse", "--verify", "--end-of-options", $"{baseline.Reference}^{{tree}}"], ctx);
		if (tree is null)
			return false;
		var treeId = tree.Trim();
		var source = await ReadGitAsync(checkout, ["cat-file", "blob", $"{treeId}:{relativePath}"], ctx);
		if (source is not null)
			return TagChanged(tag, source);
		var path = await ReadGitAsync(
			checkout,
			["--literal-pathspecs", "ls-tree", "--full-tree", "--name-only", "-z", treeId, "--", relativePath],
			ctx
		);
		return path is "";
	}

	internal static bool TagChanged(string current, string baseline)
	{
		var lines = baseline.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
		var previous = ApplicabilityAudit.FindFrontmatterTag(lines);
		if (previous is not null)
			return !string.Equals(Normalize(current), Normalize(previous.Value.Text), StringComparison.Ordinal);
		return !HasFlowFrontmatter(lines);
	}

	private static bool HasFlowFrontmatter(string[] lines) =>
		lines.Length > 1
			&& lines[0].TrimStart('\uFEFF').Trim() == "---"
			&& lines.Skip(1).Select(l => l.TrimStart()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#'))?.StartsWith('{') == true;

	private static string Normalize(string tag) =>
		string.Join(
			'\n',
			tag
				.Split('\n')
				.Where(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#'))
				.Select(line => line.TrimEnd())
		);

	private static async Task<string?> ReadGitAsync(string checkout, string[] arguments, Cancel ctx)
	{
		var start = new ProcessStartInfo("git")
		{
			WorkingDirectory = checkout,
			UseShellExecute = false,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		start.Environment["GIT_NO_LAZY_FETCH"] = "1";
		foreach (var argument in arguments)
			start.ArgumentList.Add(argument);
		try
		{
			using var process = Process.Start(start);
			if (process is null)
				return null;
			var output = process.StandardOutput.ReadToEndAsync(ctx);
			var error = process.StandardError.ReadToEndAsync(ctx);
			await process.WaitForExitAsync(ctx);
			_ = await error;
			var text = await output;
			return process.ExitCode == 0 ? text : null;
		}
		catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}
}
