// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// The published release-notes bundles of a <see cref="FakeWorld"/>, as the CDN holds them: <c>/bundle/{product}/registry.json</c>
/// lists the bundles of a product and <c>/bundle/{product}/{version}.yaml</c> is one of them. Every product has the same number of
/// releases, <c>9.1.0</c> and on, each with the same number of entries, so the registry's content is known from its shape.
/// </summary>
public sealed class FakeChangelogRegistry
{
	private static readonly string[] EntryTypes = ["feature", "enhancement", "bug-fix"];

	private readonly Dictionary<string, string> _files = [with(StringComparer.Ordinal)];
	private readonly Dictionary<string, List<string>> _versions = [with(StringComparer.Ordinal)];

	private FakeChangelogRegistry(IReadOnlyList<string> products, int releases, int entriesPerRelease)
	{
		Products = products;
		Releases = releases;
		EntriesPerRelease = entriesPerRelease;
	}

	public IReadOnlyList<string> Products { get; }
	public int Releases { get; }
	public int EntriesPerRelease { get; }

	/// <summary>The files by the path the CDN serves them at, starting with a slash.</summary>
	public IReadOnlyDictionary<string, string> Files => _files;

	/// <summary>Publishes <paramref name="releases"/> releases of <paramref name="entriesPerRelease"/> entries for every product of the world.</summary>
	public static FakeChangelogRegistry For(FakeWorld world, int releases = 2, int entriesPerRelease = 3)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(releases, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(entriesPerRelease, 1);
		var registry = new FakeChangelogRegistry(
			[.. world.Products.Products.Keys.Order(StringComparer.Ordinal)],
			releases,
			entriesPerRelease
		);
		foreach (var product in registry.Products)
			registry.Publish(product);
		return registry;
	}

	/// <summary>The titles of the entries of a release, so a test can say what a build must show.</summary>
	public static IEnumerable<string> TitlesOf(string product, string version, int entriesPerRelease) =>
		Enumerable.Range(1, entriesPerRelease).Select(n => $"Change {n} of {product} {version}");

	/// <summary>Serves <see cref="Files"/> and records what was asked for; anything else is a 404.</summary>
	public RecordingHandler Handler() => new(_files);

	/// <summary>
	/// Publishes a bundle the real bundling service wrote, as the release notes pipeline does: it becomes
	/// <c>/bundle/{product}/{version}.yaml</c> and the product's <c>registry.json</c> lists it, replacing a bundle of the same version.
	/// </summary>
	public FakeChangelogRegistry Publish(string product, string version, string bundleYaml)
	{
		_files[$"/bundle/{product}/{version}.yaml"] = bundleYaml;
		var versions = _versions.TryGetValue(product, out var existing) ? existing : _versions[product] = [];
		if (!versions.Contains(version))
			versions.Add(version);
		WriteRegistry(product);
		return this;
	}

	private void Publish(string product)
	{
		foreach (var version in Enumerable.Range(1, Releases).Select(r => $"9.{r}.0"))
			_ = Publish(product, version, BundleYaml(product, version));
	}

	private void WriteRegistry(string product) =>
		_files[$"/bundle/{product}/registry.json"] =
			$"{{\"schema_version\":1,\"product\":\"{product}\",\"bundles\":[{string.Join(",", _versions[product].Select(v => $"{{\"file\":\"{v}.yaml\",\"target\":\"{v}\"}}"))}]}}";

	private string BundleYaml(string product, string version)
	{
		var entries = TitlesOf(product, version, EntriesPerRelease).Select(
			(title, index) =>
				$"- title: {title}\n  type: {EntryTypes[index % EntryTypes.Length]}\n  products:\n  - product: {product}\n    target: {version}\n  prs:\n  - \"{index + 1}\"\n"
		);
		return $"products:\n- product: {product}\n  target: {version}\n  repo: {product}\n  owner: elastic\nentries:\n{string.Concat(entries)}";
	}

	/// <summary>A message handler that answers from the files of a <see cref="FakeChangelogRegistry"/>.</summary>
	public sealed class RecordingHandler(IReadOnlyDictionary<string, string> files) : HttpMessageHandler
	{
		private readonly List<string> _requests = [];

		public IReadOnlyList<string> RequestedPaths
		{
			get
			{
				lock (_requests)
					return [.. _requests];
			}
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			lock (_requests)
				_requests.Add(path);
			var response = files.TryGetValue(path, out var content)
				? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8) }
				: new HttpResponseMessage(HttpStatusCode.NotFound);
			return Task.FromResult(response);
		}
	}
}
