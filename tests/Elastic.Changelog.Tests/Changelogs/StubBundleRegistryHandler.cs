// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text.Json;

namespace Elastic.Changelog.Tests.Changelogs;

/// <summary>
/// Answers <c>/bundle/{product}/registry.json</c> with a registry that lists the given bundle files for every product,
/// so a local parent bundle counts as released. A product can get its own registry or a failing one. Files added with
/// <see cref="WithFile"/> are served at <c>/bundle/{product}/{file}</c>, and a file added with <see cref="WithTimeout"/> times out.
/// Any other request is a 404.
/// </summary>
internal sealed class StubBundleRegistryHandler(params (string File, string? Target)[] bundles) : HttpMessageHandler
{
	private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);
	private readonly Dictionary<string, string> _productRegistries = new(StringComparer.Ordinal);
	private readonly Dictionary<string, HttpStatusCode> _productStatuses = new(StringComparer.Ordinal);
	private readonly HashSet<string> _timeouts = new(StringComparer.Ordinal);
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

	/// <summary>The given product lists these bundle files, where every other product lists the default ones.</summary>
	public StubBundleRegistryHandler WithProductRegistry(string product, params string[] files)
	{
		_productRegistries[product] = RegistryJson(product, [.. files.Select(f => (f, (string?)null))]);
		return this;
	}

	/// <summary>The registry of the given product answers with this status.</summary>
	public StubBundleRegistryHandler WithProductRegistryStatus(string product, HttpStatusCode status)
	{
		_productStatuses[product] = status;
		return this;
	}

	/// <summary>The request for this file never completes: the HTTP client reports a timeout.</summary>
	public StubBundleRegistryHandler WithTimeout(string product, string fileName)
	{
		_ = _timeouts.Add($"/bundle/{product}/{fileName}");
		return this;
	}

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath;
		RequestedPaths.Add(path);

		if (_timeouts.Contains(path))
			throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout.");

		var segments = path.Trim('/').Split('/');
		if (segments is not ["bundle", _, "registry.json"])
			return Task.FromResult(
				_files.TryGetValue(path, out var content) ? Ok(content) : new HttpResponseMessage(HttpStatusCode.NotFound)
			);

		var product = segments[1];
		if (_productStatuses.TryGetValue(product, out var productStatus))
			return Task.FromResult(new HttpResponseMessage(productStatus));

		if (_productRegistries.TryGetValue(product, out var productRegistry))
			return Task.FromResult(Ok(productRegistry));

		if (_registryStatus is { } status)
			return Task.FromResult(new HttpResponseMessage(status));

		return Task.FromResult(Ok(_registryBody ?? RegistryJson(product, bundles)));
	}

	private static string RegistryJson(string product, (string File, string? Target)[] listed) =>
		JsonSerializer.Serialize(new
		{
			schema_version = 1,
			product,
			bundles = listed.Select(b => new { file = b.File, target = b.Target })
		});

	private static HttpResponseMessage Ok(string content) => new(HttpStatusCode.OK) { Content = new StringContent(content) };
}
