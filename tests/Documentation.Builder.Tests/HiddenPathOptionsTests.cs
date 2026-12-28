// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics;
using System.Text.Json.Nodes;
using AwesomeAssertions;

namespace Documentation.Builder.Tests;

/// <summary>
/// The path options whose value is the default in every real use are hidden from the CLI reference and the schema.
/// Hiding must not break a caller: each one still parses.
/// </summary>
public class HiddenPathOptionsTests
{
	// Command path, then the hidden options. The arguments are what the command needs before it reads the option.
	public static IEnumerable<(string[] Command, string[] Arguments, string Option)> HiddenOptions() =>
		[
			(["serve"], [], "path"),
			(["diff"], [], "path"),
			(["format"], ["--check"], "path"),
			(["mv"], ["a", "b"], "path"),
			(["index"], [], "path"),
			(["assembler", "serve"], [], "path"),
			(["codex", "serve"], [], "path"),
			(["codex", "build"], ["codex.yml"], "output"),
			(["codex"], ["codex.yml"], "output"),
			(["inbound-links", "validate-link-reference"], [], "file"),
			(["inbound-links", "validate-link-reference"], [], "path"),
			(["release", "serverless"], ["kibana", "abc123def456"], "output-dir"),
			(["changelog", "ci", "changelog-file", "generate"], ["1"], "staging-dir"),
			(["changelog", "ci", "changelog-file", "generate"], ["1"], "output-dir"),
		];

	// Parse-only: argh 0.31 ignores [Hidden] on the members of an [AsParameters] type, so `build --path` stays in the schema.
	public static IEnumerable<(string[] Command, string[] Arguments, string Option)> VisibleButKept() => [(["build"], [], "path"),];

	// Options that are also hidden under their short name.
	public static IEnumerable<(string[] Command, string[] Arguments)> HiddenShortPath() =>
		[
			(["build"], []),
			(["serve"], []),
			(["diff"], []),
			(["format"], ["--check"]),
			(["mv"], ["a", "b"]),
			(["inbound-links", "validate-link-reference"], []),
		];

	private static readonly Lazy<JsonNode> Schema = new(() => JsonNode.Parse(Run(["__schema"]).Output)!);

	[Test]
	[MethodDataSource(nameof(HiddenOptions))]
	public void Schema_HiddenOption_IsMarkedHidden(string[] command, string[] _, string option)
	{
		var parameter = FindParameter(command, option);

		parameter.Should().NotBeNull($"'{string.Join(' ', command)}' has --{option}");
		(parameter!["hidden"]?.GetValue<bool>() ?? false).Should().BeTrue();
	}

	[Test]
	[MethodDataSource(nameof(HiddenOptions))]
	[MethodDataSource(nameof(VisibleButKept))]
	public void Parse_HiddenOption_IsStillAccepted(string[] command, string[] arguments, string option)
	{
		// Without a value the parser stops before the command runs, and it can only say so for a flag it knows.
		var result = Run([.. command, .. arguments, $"--{option}"]);

		result.Output.Should().Contain($"missing value for flag --{option}");
		result.Output.Should().NotContain("unknown option");
	}

	[Test]
	[MethodDataSource(nameof(HiddenShortPath))]
	public void Parse_HiddenShortPath_IsStillAccepted(string[] command, string[] arguments)
	{
		var result = Run([.. command, .. arguments, "-p"]);

		// The pre-host global-option scan prints "unknown short option" for any short flag it does not own, so only the command's own error counts.
		result.Output.Should().Contain("missing value for short flag '-p'");
	}

	[Test]
	public void Parse_UnknownOption_IsRejected() =>
		Run(["build", "--no-such-option"]).Output.Should().Contain("unknown option '--no-such-option'");

	private static JsonNode? FindParameter(string[] command, string option)
	{
		var node = Schema.Value;
		JsonNode? cmd = null;
		for (var i = 0; i < command.Length; i++)
		{
			var segment = command[i];
			var isLast = i == command.Length - 1;
			var ns = node["namespaces"]?.AsArray().FirstOrDefault(n => n!["segment"]!.GetValue<string>() == segment);
			if (ns is not null)
			{
				node = ns;
				cmd = isLast ? ns["defaultCommand"] : null;
				continue;
			}
			cmd = node["commands"]!.AsArray().SingleOrDefault(c => c!["name"]!.GetValue<string>() == segment);
		}
		return cmd?["parameters"]?.AsArray().FirstOrDefault(p => p!["name"]!.GetValue<string>() == option);
	}

	private static (int ExitCode, string Output) Run(string[] arguments)
	{
		var dll = Path.Combine(AppContext.BaseDirectory, "docs-builder.dll");
		var startInfo = new ProcessStartInfo("dotnet")
		{
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			WorkingDirectory = AppContext.BaseDirectory,
		};
		startInfo.ArgumentList.Add(dll);
		foreach (var argument in arguments)
			startInfo.ArgumentList.Add(argument);

		using var process = Process.Start(startInfo)!;
		var error = process.StandardError.ReadToEndAsync();
		var output = process.StandardOutput.ReadToEnd();
		if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
		{
			process.Kill(entireProcessTree: true);
			throw new TimeoutException($"docs-builder {string.Join(' ', arguments)} did not finish");
		}
		return (process.ExitCode, output + error.GetAwaiter().GetResult());
	}
}
