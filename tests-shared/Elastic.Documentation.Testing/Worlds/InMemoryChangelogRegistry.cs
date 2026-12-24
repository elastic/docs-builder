// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

namespace Elastic.Documentation.Testing.Worlds;

/// <summary>
/// The published release-notes bundles of a world, served as the CDN serves them: <c>/bundle/{product}/registry.json</c>
/// lists the bundles of a product and <c>/bundle/{product}/{file}</c> returns one. Anything that was not published is a 404,
/// and every request is recorded, so a test can prove a build asked only for what the world holds.
/// </summary>
public sealed class InMemoryChangelogRegistry : HttpMessageHandler
{
	private readonly ConcurrentDictionary<string, List<(string File, string? Target)>> _listed = new(StringComparer.Ordinal);
	private readonly ConcurrentDictionary<string, string> _files = new(StringComparer.Ordinal);
	private readonly ConcurrentQueue<string> _requests = new();

	public IReadOnlyCollection<string> RequestedPaths => [.. _requests];

	/// <summary>Publishes a bundle file for a product, so it is listed in the registry and served.</summary>
	public InMemoryChangelogRegistry Publish(string product, string fileName, string yaml, string? target = null)
	{
		_files[$"/bundle/{product}/{fileName}"] = yaml;
		_ = _listed.AddOrUpdate(product, _ => [(fileName, target)], (_, list) =>
		{
			list.RemoveAll(b => b.File == fileName);
			list.Add((fileName, target));
			return list;
		});
		return this;
	}

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath;
		_requests.Enqueue(path);

		if (path.Trim('/').Split('/') is ["bundle", var product, "registry.json"])
			return Task.FromResult(_listed.TryGetValue(product, out var listed) ? Ok(RegistryJson(product, listed)) : NotFound());

		return Task.FromResult(_files.TryGetValue(path, out var content) ? Ok(content) : NotFound());
	}

	private static string RegistryJson(string product, List<(string File, string? Target)> listed) =>
		JsonSerializer.Serialize(new
		{
			schema_version = 1,
			product,
			bundles = listed.Select(b => new { file = b.File, target = b.Target })
		});

	private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content) };

	private static HttpResponseMessage NotFound() => new(HttpStatusCode.NotFound);
}
