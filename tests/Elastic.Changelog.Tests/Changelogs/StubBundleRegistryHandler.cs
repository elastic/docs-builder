// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.Json;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// Answers <c>/bundle/{product}/registry.json</c> with a registry that lists the given bundle files for every product,
/// so a local parent bundle counts as released. Any other request is a 404.
/// </summary>
internal sealed class StubBundleRegistryHandler(params (string File, string? Target)[] bundles) : HttpMessageHandler
{
	private readonly HttpStatusCode? _registryStatus;

	public StubBundleRegistryHandler(HttpStatusCode registryStatus) : this() => _registryStatus = registryStatus;

	public List<string> RequestedPaths { get; } = [];

	public static StubBundleRegistryHandler Listing(params string[] files) => new([.. files.Select(f => (f, (string?)null))]);

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath;
		RequestedPaths.Add(path);

		var segments = path.Trim('/').Split('/');
		if (segments is not ["bundle", _, "registry.json"])
			return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

		if (_registryStatus is { } status)
			return Task.FromResult(new HttpResponseMessage(status));

		var json = JsonSerializer.Serialize(new
		{
			schema_version = 1,
			product = segments[1],
			bundles = bundles.Select(b => new { file = b.File, target = b.Target })
		});
		return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
	}
}
