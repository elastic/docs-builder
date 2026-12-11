// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Documentation.Builder.Commands;

/// <summary>
/// Turns the old invocation of a renamed command into the new one when a flag became a positional argument.
/// Used by the hidden aliases in <c>Program.cs</c>.
/// </summary>
internal static class ChangelogAliasRewrites
{
	public static string[] MetadataToPositional(string[] args) => FlagToPositional("--metadata", args);

	public static string[] ArtifactTypeToPositional(string[] args) => FlagToPositional("--artifact-type", args);

	/// <summary>Moves <c>--flag value</c> or <c>--flag=value</c> to the front as a bare value. Without the flag the arguments pass through.</summary>
	public static string[] FlagToPositional(string flag, string[] args)
	{
		var prefix = flag + "=";
		for (var i = 0; i < args.Length; i++)
		{
			if (args[i].StartsWith(prefix, StringComparison.Ordinal))
				return [args[i][prefix.Length..], .. args[..i], .. args[(i + 1)..]];
			if (args[i] == flag && i + 1 < args.Length)
				return [args[i + 1], .. args[..i], .. args[(i + 2)..]];
		}
		return args;
	}
}
