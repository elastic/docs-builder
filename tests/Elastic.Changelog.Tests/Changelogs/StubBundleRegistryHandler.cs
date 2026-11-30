// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.Json;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// Answers <c>/bundle/{product}/registry.json</c> with a registry that lists the given bundle files for every product,
/// so a local parent bundle counts as released. Files added with <see cref="WithFile"/> are served at
/// <c>/bundle/{product}/{file}</c>. Any other request is a 404.
/// </summary>
internal sealed class StubBundleRegistryHandler(params (string File, string? Target)[] bundles) : HttpMessageHandler
{
	private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
	private HttpStatusCode? _registryStatus;
	private string? _registryBody;

	public StubBundleRegistryHandler(HttpStatusCode registryStatus) : this() => _registryStatus = registryStatus;

	public List<string> RequestedPaths { get; } = [];

	public static StubBundleRegistryHandler Listing(params string[] files) => new([.. files.Select(f => (f, (string?)null))]);

	/// <summary>A registry whose body is the given JSON, for payloads the producer would never write.</summary>
	public static StubBundleRegistryHandler WithRegistryBody(string json) => new() { _registryBody = json };

	public StubBundleRegistryHandler WithFile(string product, string fileName, string content)
	{
		_files[$"/bundle/{product}/{fileName}"] = content;
		return this;
	}

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath;
		RequestedPaths.Add(path);

		var segments = path.Trim('/').Split('/');
		if (segments is not ["bundle", _, "registry.json"])
			return Task.FromResult(
				_files.TryGetValue(path, out var content) ? Ok(content) : new HttpResponseMessage(HttpStatusCode.NotFound)
			);

		if (_registryStatus is { } status)
			return Task.FromResult(new HttpResponseMessage(status));

		var json = _registryBody
			?? JsonSerializer.Serialize(new
			{
				schema_version = 1,
				product = segments[1],
				bundles = bundles.Select(b => new { file = b.File, target = b.Target })
			});
		return Task.FromResult(Ok(json));
	}

	private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content) };
}
