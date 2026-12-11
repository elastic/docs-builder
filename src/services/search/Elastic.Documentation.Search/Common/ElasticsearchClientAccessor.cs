// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Clients.Elasticsearch;
using Elastic.Clients.Elasticsearch.Serialization;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Search;
using Elastic.Documentation.Search.Contract;
using Elastic.Transport;

namespace Elastic.Documentation.Search.Common;

/// <summary>
/// Shared singleton accessor for the Elasticsearch client.
/// Both Navigation Search (autocomplete) and FullSearch gateways share this client instance.
/// </summary>
public class ElasticsearchClientAccessor : IDisposable
{
	private readonly ElasticsearchClientSettings _clientSettings;
	private readonly SingleNodePool _nodePool;
	public ElasticsearchClient Client { get; }
	public ElasticsearchEndpoint Endpoint { get; }
	public SearchTuning SearchTuning { get; }

	/// <summary>
	/// Index target for search queries. When <c>DOCUMENTATION_ELASTIC_INDEX_OVERRIDE</c> is set,
	/// this contains the override value (which may be comma-separated for multiple indices);
	/// otherwise it is derived from <see cref="DocumentationEndpoints.BuildType"/> and <see cref="DocumentationEndpoints.ResourceEnvironment"/>.
	/// </summary>
	public string SearchIndex { get; }

	public string? RulesetName { get; }
	public IReadOnlyDictionary<string, string[]> SynonymBiDirectional { get; }
	public IReadOnlyCollection<string> DiminishTerms { get; }

	/// <param name="endpoints">The cluster and index to search.</param>
	/// <param name="searchConfiguration">The search tuning: synonyms, rules and the semantic switch.</param>
	/// <param name="requestInvoker">
	/// Sends the requests in place of the transport's HTTP invoker. Tools that need the request a service would send, without a
	/// cluster, pass an invoker that records it. Defaults to the transport's own, so a service behaves as before.
	/// </param>
	public ElasticsearchClientAccessor(
		DocumentationEndpoints endpoints,
		SearchTuning searchConfiguration,
		IRequestInvoker? requestInvoker = null
	)
	{
		var endpoint = endpoints.Elasticsearch;
		Endpoint = endpoint;
		SearchTuning = searchConfiguration;
		SynonymBiDirectional = searchConfiguration.SynonymBiDirectional;
		DiminishTerms = searchConfiguration.DiminishTerms;

		var computedIndex = DocumentationMappingContext
			.DocumentationDocumentSemantic
			.CreateContext(type: endpoints.BuildType, env: endpoints.ResourceEnvironment)
			.ResolveReadTarget();

		SearchIndex = !string.IsNullOrEmpty(endpoints.SearchIndexOverride) ? endpoints.SearchIndexOverride : computedIndex;

		RulesetName = searchConfiguration.Rules.Count > 0 ? $"docs-ruleset-{endpoints.BuildType}-{endpoints.ResourceEnvironment}" : null;

		_nodePool = new SingleNodePool(endpoint.Uri);
		var auth = endpoint.ApiKey is { } apiKey
			? (AuthorizationHeader)new ApiKey(apiKey)
			: endpoint is { Username: { } username, Password: { } password } ? new BasicAuthentication(username, password) : null!;

		static Serializer SourceSerializer(Serializer _, IElasticsearchClientSettings settings) =>
			new DefaultSourceSerializer(settings, ElasticsearchClientJsonResolver.Default);

		_clientSettings = (requestInvoker is null
			? new ElasticsearchClientSettings(_nodePool, SourceSerializer)
			: new ElasticsearchClientSettings(_nodePool, requestInvoker, SourceSerializer))
			.DefaultIndex(SearchIndex)
			.Authentication(auth)
			// Unlimited connections so a load surge actually reaches the (serverless) cluster and lets it
			// autoscale, instead of self-throttling to the transport default (80) and parking requests in
			// connection-pool wait. The RequestTimeout below is what bounds peak in-flight sockets.
			.ConnectionLimit(-1)
			// Fail-fast: the transport default (60s) lets a cold/slow query hang and hold a connection;
			// 20s sheds genuinely stuck requests while still allowing for serverless cold-start latency.
			.RequestTimeout(TimeSpan.FromSeconds(20));

		Client = new ElasticsearchClient(_clientSettings);
	}

	/// <summary>
	/// Extracts the ruleset name from the index name.
	/// Index name format: "semantic-docs-{namespace}-latest" -> ruleset: "docs-ruleset-{namespace}"
	/// The namespace may contain hyphens (e.g., "codex-internal"), so we extract everything
	/// between the "semantic-docs-" prefix and the "-latest" suffix.
	/// </summary>
	private static string? ExtractRulesetName(string indexName)
	{
		const string prefix = "semantic-docs-";
		const string suffix = "-latest";
		if (!indexName.StartsWith(prefix, StringComparison.Ordinal) || !indexName.EndsWith(suffix, StringComparison.Ordinal))
			return null;

		var ns = indexName[prefix.Length..^suffix.Length];
		return string.IsNullOrEmpty(ns) ? null : $"docs-ruleset-{ns}";
	}

	/// <summary>
	/// Tests connectivity to the Elasticsearch cluster.
	/// </summary>
	public async Task<bool> CanConnect(Cancel ctx) => (await Client.PingAsync(ctx)).IsValidResponse;

	/// <inheritdoc />
	public void Dispose()
	{
		GC.SuppressFinalize(this);
		((IDisposable)_clientSettings).Dispose();
		_nodePool.Dispose();
	}
}
