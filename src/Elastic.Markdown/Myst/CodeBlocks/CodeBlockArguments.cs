// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics.CodeAnalysis;

namespace Elastic.Markdown.Myst.CodeBlocks;

public record CodeBlockArguments
{
	public static CodeBlockArguments Default { get; } = new();
	public static string[] KnownKeys { get; } = ["callouts", "subs", "focus"];
	public static string KnownKeysString { get; } = string.Join(", ", KnownKeys);

	public bool UseCallouts { get; private set; } = true;
	public bool UseSubstitutions { get; private set; }

	/// <summary>The lines readers see first, counted as the gutter numbers them. Empty when the whole block shows.</summary>
	public IReadOnlyList<LineRange> Focus { get; private set; } = [];

	private CodeBlockArguments() { }

	public static bool TryParse(ReadOnlySpan<char> args, [NotNullWhen(true)] out CodeBlockArguments? codeBlockArgs)
	{
		codeBlockArgs = null;

		if (args.IsWhiteSpace())
		{
			codeBlockArgs = Default;
			return true;
		}

		var blockArgs = new CodeBlockArguments();
		foreach (var part in args.Split(','))
		{
			var currentPart = args[part];
			if (currentPart.Contains('='))
			{
				var equalIndex = currentPart.IndexOf('=');
				var key = currentPart[..equalIndex].Trim();
				var value = currentPart[(equalIndex + 1)..].Trim();

				if (key is "focus")
				{
					if (!LineRange.TryParseList(value, out var ranges))
						return false;
					blockArgs.Focus = ranges;
					continue;
				}

				if (!Assign(key, blockArgs, bool.TryParse(value, out var b) ? b : null))
					return false;
			}
			else
			{
				var key = currentPart.Trim();
				if (!Assign(key, blockArgs, true))
					return false;
			}
		}

		codeBlockArgs = blockArgs;
		return true;
	}

	private static bool Assign(ReadOnlySpan<char> key, CodeBlockArguments blockArgs, bool? value = null)
	{
		switch (key)
		{
			case "callouts":
				blockArgs.UseCallouts = value ?? true;
				break;
			case "subs":
				blockArgs.UseSubstitutions = value ?? false;
				break;
			default:
				return false;
		}

		return true;
	}
}

/// <summary>An inclusive range of 1-based line numbers, written <c>14-20</c>, or <c>5</c> for one line.</summary>
public readonly record struct LineRange(int From, int To)
{
	public override string ToString() => From == To ? $"{From}" : $"{From}-{To}";

	/// <summary>Parses ranges separated by spaces, such as <c>1-3 12-20</c>. Commas already separate the fence arguments.</summary>
	public static bool TryParseList(ReadOnlySpan<char> value, out IReadOnlyList<LineRange> ranges)
	{
		var parsed = new List<LineRange>();
		ranges = [];
		foreach (var part in value.Split(' '))
		{
			var token = value[part].Trim();
			if (token.IsEmpty)
				continue;
			if (!TryParseOne(token, out var range))
				return false;
			parsed.Add(range);
		}
		if (parsed.Count == 0)
			return false;
		ranges = [.. parsed.OrderBy(r => r.From)];
		return true;
	}

	private static bool TryParseOne(ReadOnlySpan<char> token, out LineRange range)
	{
		range = default;
		var dash = token.IndexOf('-');
		var fromText = dash < 0 ? token : token[..dash];
		var toText = dash < 0 ? token : token[(dash + 1)..];
		if (!int.TryParse(fromText, out var from) || !int.TryParse(toText, out var to) || from < 1 || to < from)
			return false;
		range = new LineRange(from, to);
		return true;
	}
}
