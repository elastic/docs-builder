// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using System.Text.Json.Nodes;
using Nullean.Argh;

namespace Elastic.SiteSearch.Cli.Commands;

/// <summary>Tooling around the documentation site's search.</summary>
internal sealed class SearchCommands
{
	/// <summary>
	/// Prints the Elasticsearch request the documentation search sends for a query: a <c>builder</c> target for judy, the search relevance tool.
	/// </summary>
	/// <remarks>
	/// Reads one JSON line per query on stdin, <c>{"v":1,"id":1,"query":"…","size":10,"params":{…}}</c>, and prints one line per query,
	/// <c>{"id":1,"index":"…","dsl":{…},"retries":[{…}]}</c>, or <c>{"id":1,"error":"…"}</c>. Without stdin it reads <c>JUDY_QUERY</c> and <c>JUDY_SIZE</c>. <c>retries</c> lists the requests the product sends after the first when a page comes back empty; judy reads only <c>dsl</c>. The request is built
	/// by the product's own search code, against no cluster: nothing is sent. A line's <c>params</c> override the options: <c>path</c> and <c>text</c>.
	/// In judy.yaml: <c>command: essc search build-request --path full</c>, <c>lifetime: process</c>.
	/// </remarks>
	/// <param name="path">The search path: <c>full</c>, <c>navigation</c> or <c>api</c>.</param>
	/// <param name="text">Also ask for each page's description and body, so a judge can read them.</param>
	/// <param name="ct">Cancellation token.</param>
	public async Task BuildRequest(string path = SearchRequestBuilder.Full, bool text = false, Cancel ct = default)
	{
		using var builder = SearchRequestBuilder.FromEnvironment();
		var output = Console.Out;
		if (Console.IsInputRedirected)
		{
			while (await Console.In.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
			{
				if (string.IsNullOrWhiteSpace(line))
					continue;
				await output.WriteLineAsync(
					(await AnswerAsync(builder, line, path, text, ct).ConfigureAwait(false)).AsMemory(),
					ct
				).ConfigureAwait(false);
				await output.FlushAsync(ct).ConfigureAwait(false);
			}

			return;
		}

		var query = Environment.GetEnvironmentVariable("JUDY_QUERY")
			?? throw new InvalidOperationException("Pipe a judy request line to stdin, or set JUDY_QUERY.");
		var size = int.TryParse(Environment.GetEnvironmentVariable("JUDY_SIZE"), out var s) ? s : 10;
		var single = new JsonObject { ["query"] = query, ["size"] = size }.ToJsonString();
		await output.WriteLineAsync(
			(await AnswerAsync(builder, single, path, text, ct).ConfigureAwait(false)).AsMemory(),
			ct
		).ConfigureAwait(false);
	}

	/// <summary>
	/// Prints the documentation search's request as a judy Query DSL template, for a <c>dsl</c> target that <c>judy suggest</c> can rewrite.
	/// </summary>
	/// <remarks>
	/// The request is built for a three-word stand-in query and its text is replaced by <c>{{query}}</c>, the page size by <c>{{size}}</c>.
	/// A template has one shape, the one the product gives a query of three words. Use the <c>full</c> path: the navigation paths shape their request by the
	/// query and retry a typo as a second request, so a template of them scores lower than the product. Regenerate it whenever the search code changes.
	/// </remarks>
	/// <param name="path">The search path: <c>full</c>, <c>navigation</c> or <c>api</c>.</param>
	/// <param name="ct">Cancellation token.</param>
	public async Task Template(string path = SearchRequestBuilder.Full, Cancel ct = default)
	{
		using var builder = SearchRequestBuilder.FromEnvironment();
		var template = await builder.BuildTemplateAsync(path, ct).ConfigureAwait(false);
		await Console
			.Out
			.WriteLineAsync(template.ToJsonString(new JsonSerializerOptions { WriteIndented = true }).AsMemory(), ct)
			.ConfigureAwait(false);
	}

	/// <summary>The output line for one input line. A failure is an <c>error</c> line, so one bad query does not end a long-lived process.</summary>
	internal static async Task<string> AnswerAsync(SearchRequestBuilder builder, string line, string path, bool text, Cancel ct)
	{
		JsonNode? id = null;
		try
		{
			var request = JsonNode.Parse(line) as JsonObject ?? throw new FormatException("A request line is a JSON object.");
			id = request["id"]?.DeepClone();
			var query = request["query"]?.GetValue<string>() ?? throw new FormatException("A request line needs a query.");
			var size = request["size"]?.GetValue<int>() ?? 10;
			var parameters = request["params"] as JsonObject;
			path = parameters?["path"]?.GetValue<string>() ?? path;
			if (parameters?["text"] is { } t)
				text = bool.TryParse(t.ToString(), out var parsed) && parsed;
			var built = await builder.BuildAsync(path, query, size, text, ct).ConfigureAwait(false);
			var result = new JsonObject();
			if (id is not null)
				result["id"] = id;
			result["index"] = built.Index;
			result["dsl"] = built.Dsl;
			if (built.Retries.Count > 0)
				result["retries"] = new JsonArray(built.Retries.ToArray());
			return result.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
		}
		catch (Exception e) when (e is FormatException or InvalidOperationException or ArgumentException or JsonException)
		{
			var result = new JsonObject();
			if (id is not null)
				result["id"] = id;
			result["error"] = e.Message;
			return result.ToJsonString();
		}
	}
}
