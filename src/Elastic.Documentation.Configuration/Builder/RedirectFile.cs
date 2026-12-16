// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Links;
using SharpYaml.Model;
using static Elastic.Documentation.SymlinkValidator;

namespace Elastic.Documentation.Configuration.Builder;

public record RedirectFile
{
	public Dictionary<string, LinkRedirect>? Redirects { get; }
	public IFileInfo Source { get; }
	private IDocumentationSetContext Context { get; }

	public RedirectFile(IDocumentationSetContext context, IFileInfo? source = null)
	{
		var docsetConfigurationPath = context.ConfigurationPath;
		var redirectFileName = docsetConfigurationPath.Name.StartsWith('_') ? "_redirects.yml" : "redirects.yml";
		var redirectFileInfo = docsetConfigurationPath
			.FileSystem
			.FileInfo
			.New(System.IO.Path.Join(docsetConfigurationPath.Directory!.FullName, redirectFileName));
		Source = source ?? redirectFileInfo;
		Context = context;

		if (!Source.Exists)
			return;

		// Validate that the redirects.yml is not a symlink (security: prevents path traversal attacks)
		EnsureNotSymlink(Source);

		var reader = new YamlStreamReader(Source, Context.Collector);
		try
		{
			foreach (var entry in reader.Read())
			{
				switch (entry.Key)
				{
					case "redirects":
						Redirects = ReadRedirects(reader, entry.Entry) switch
						{
							Loaded<Dictionary<string, LinkRedirect>> loaded => loaded.Value,
							Unreadable<Dictionary<string, LinkRedirect>> => null,
							_ => throw new InvalidOperationException("LoadResult has no value")
						};
						break;
					default:
						reader.EmitUnknownKey("$", entry.Entry.Key, KnownTopLevelKeys);
						break;
				}
			}
		}
		catch (Exception e)
		{
			reader.EmitError("Could not load docset.yml", e);
			throw;
		}
	}

	private static readonly string[] KnownTopLevelKeys = ["redirects"];
	private static readonly string[] KnownRedirectKeys = ["to", "anchors", "many"];
	private static readonly string[] KnownManyKeys = ["to", "anchors"];

	// The three readers below report what they find on the YamlStreamReader as they go, so the findings of an Unreadable are empty.

	/// <summary><see cref="Unreadable{T}"/> when the <c>redirects</c> node is not a mapping (the reader has reported it).</summary>
	private static LoadResult<Dictionary<string, LinkRedirect>> ReadRedirects(
		YamlStreamReader reader,
		KeyValuePair<YamlElement, YamlElement?> entry
	)
	{
		if (!reader.ReadObjectDictionary(entry, out var mapping))
			return new Unreadable<Dictionary<string, LinkRedirect>>([]);

		var dictionary = new Dictionary<string, LinkRedirect>(StringComparer.OrdinalIgnoreCase);

		foreach (var entryValue in mapping)
		{
			if (entryValue.Key is not YamlValue scalar)
				continue;
			var key = scalar.Value;
			if (entryValue.Value is YamlValue)
			{
				var to = reader.ReadString(entryValue);
				dictionary.Add(
					key,
					!string.IsNullOrEmpty(to)
						? to.StartsWith('!')
							? new LinkRedirect { To = to.TrimStart('!'), Anchors = LinkRedirect.CatchAllAnchors }
							: new LinkRedirect { To = to }
						: new LinkRedirect { To = "index.md", Anchors = LinkRedirect.CatchAllAnchors }
				);
				continue;
			}

			if (!reader.ReadObjectDictionary(entryValue, out var valueMapping))
				continue;

			// An entry that names no usable target is left out of the table.
			if (ReadLinkRedirect(reader, key, valueMapping) is Loaded<LinkRedirect> linkRedirect)
				dictionary.Add(key, linkRedirect.Value);
		}

		return new Loaded<Dictionary<string, LinkRedirect>>(dictionary, []);
	}

	/// <summary><see cref="Unreadable{T}"/> when the entry names no usable target (no <c>to</c>, <c>anchors</c> or <c>many</c>).</summary>
	private static LoadResult<LinkRedirect> ReadLinkRedirect(YamlStreamReader reader, string file, YamlMapping mapping)
	{
		var redirect = new LinkRedirect();
		foreach (var entryValue in mapping)
		{
			if (entryValue.Key is not YamlValue scalar)
				continue;
			var key = scalar.Value;
			switch (key)
			{
				case "anchors":
					redirect = redirect with { Anchors = reader.ReadDictionaryNullValue(entryValue) };
					continue;
				case "to":
					var to = reader.ReadString(entryValue);
					if (to is not null)
						redirect = redirect with { To = to };
					continue;
				case "many":
					// Not a sequence, or no usable entry in it: the redirect has no Many.
					var many = ReadManyRedirects(reader, file, entryValue.Value) switch
					{
						Loaded<LinkSingleRedirect[]> loaded => loaded.Value,
						Unreadable<LinkSingleRedirect[]> => null,
						_ => throw new InvalidOperationException("LoadResult has no value")
					};
					redirect = redirect with { Many = many };
					continue;
				default:
					reader.EmitUnknownKey($"$.redirects['{file}']", entryValue.Key, KnownRedirectKeys);
					continue;
			}
		}

		if (redirect.To is null && redirect.Anchors is null && redirect.Many is null)
			return new Unreadable<LinkRedirect>([]);

		if (redirect.To is null && redirect.Many is null or { Length: 0 })
			return new Loaded<LinkRedirect>(redirect with { To = file }, []);

		return string.IsNullOrEmpty(redirect.To) && redirect.Many is null or { Length: 0 }
			? new Unreadable<LinkRedirect>([])
			: new Loaded<LinkRedirect>(redirect, []);
	}

	/// <summary><see cref="Unreadable{T}"/> when the node is not a sequence or holds no entry at all.</summary>
	private static LoadResult<LinkSingleRedirect[]> ReadManyRedirects(YamlStreamReader reader, string file, YamlElement? node)
	{
		if (node is not YamlSequence sequence)
			return new Unreadable<LinkSingleRedirect[]>([]);

		var redirects = new List<LinkSingleRedirect>();
		foreach (var entryValue in sequence)
		{
			if (entryValue is not YamlMapping mapping)
				continue;
			var redirect = new LinkRedirect();
			foreach (var keyValue in mapping)
			{
				if (keyValue.Key is not YamlValue scalar)
					continue;
				var key = scalar.Value;
				switch (key)
				{
					case "anchors":
						redirect = redirect with { Anchors = reader.ReadDictionaryNullValue(keyValue) };
						continue;
					case "to":
						var to = reader.ReadString(keyValue);
						if (to is not null)
							redirect = redirect with { To = to };
						continue;
					default:
						reader.EmitUnknownKey($"$.redirects['{file}'].many", keyValue.Key, KnownManyKeys);
						continue;
				}
			}

			if (redirect.To is null && redirect.Anchors is not null && redirect.Anchors.Count >= 0)
				redirect = redirect with { To = file };
			redirects.Add(redirect);
		}

		// An empty sequence has no entries; a sequence whose entries are all filtered out below is still Loaded, with an empty array.
		if (redirects.Count == 0)
			return new Unreadable<LinkSingleRedirect[]>([]);

		return new Loaded<LinkSingleRedirect[]>(
			[.. redirects.Where(r => r.To is not null && r.Anchors is not null && r.Anchors.Count >= 0)],
			[]
		);
	}
}
