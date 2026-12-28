// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Security.Cryptography.X509Certificates;
using Elastic.Transport;

namespace Elastic.Documentation.Configuration;

public class DocumentationEndpoints
{
	public required ElasticsearchEndpoint Elasticsearch { get; init; }

	/// <summary>
	/// Index namespace for environment isolation. Maps to the <c>{env}</c> placeholder
	/// in index name templates. Overridden by the assembler <c>--environment</c> flag.
	/// </summary>
	public string Environment { get; set; } = "dev";

	/// <summary>
	/// The instance of <see cref="Environment"/>, from the <c>DOCS_INSTANCE</c> env var. Several instances build from one
	/// environment and each keep their own search resources. <c>null</c> when the environment has no instances.
	/// </summary>
	public string? Instance { get; set; }

	/// <summary>
	/// What search resources (indices, aliases, the synonym set, the query ruleset) are named after: the environment, or the
	/// environment and its instance. Without an instance it is <see cref="Environment"/>, so the names are unchanged.
	/// </summary>
	public string ResourceEnvironment => DocsInstance.ResourceEnvironment(Environment, Instance);

	/// <summary>The search-time synonym set the indexer publishes and the index analyzers refer to.</summary>
	public string SynonymSetName => $"docs-{BuildType}-{ResourceEnvironment}";

	/// <summary>The query ruleset the indexer publishes and the search services apply.</summary>
	public string RulesetName => $"docs-ruleset-{BuildType}-{ResourceEnvironment}";

	/// <summary>
	/// Build type identifier (assembler, isolated, codex). Controlled by DOCS_BUILD_TYPE env var.
	/// </summary>
	public string BuildType { get; set; } = "isolated";

	/// <summary>
	/// Optional comma-separated list of index names that override the computed search index.
	/// When set, search queries target these indices instead of the one derived from
	/// <see cref="BuildType"/> and <see cref="Environment"/>.
	/// Controlled by <c>DOCUMENTATION_ELASTIC_INDEX_OVERRIDE</c> env var.
	/// </summary>
	public string? SearchIndexOverride { get; set; }
}

public class ElasticsearchEndpoint
{
	public static ElasticsearchEndpoint Default { get; } = new() { Uri = new Uri("https://localhost:9200") };

	public required Uri Uri { get; set; }
	public string? Username { get; set; }
	public string? Password { get; set; }
	public string? ApiKey { get; set; }

	/// <summary>The transport to use instead of one connected to <see cref="Uri"/>, for a world that answers in memory.</summary>
	public DistributedTransport? Transport { get; set; }

	// inference options
	public int SearchNumThreads { get; set; } = 8;
	public int IndexNumThreads { get; set; } = 4; // Reduced for Serverless rate limits
	public bool NoElasticInferenceService { get; set; }

	// channel buffer options
	public int BufferSize { get; set; } = 100; // Reduced for Serverless rate limits
	public int MaxRetries { get; set; } = 5; // Increased for 429 retries

	// connection options
	public bool DebugMode { get; set; }
	public string? CertificateFingerprint { get; set; }
	public string? ProxyAddress { get; set; }
	public string? ProxyPassword { get; set; }
	public string? ProxyUsername { get; set; }

	public bool DisableSslVerification { get; set; }
	public X509Certificate? Certificate { get; set; }
	public bool CertificateIsNotRoot { get; set; }
	public TimeSpan? BootstrapTimeout { get; set; }
	public bool ForceReindex { get; set; }

	/// <summary>
	/// Enable AI enrichment of documents using LLM-generated metadata.
	/// When enabled, documents are enriched with summaries, search queries, and questions.
	/// </summary>
	public bool EnableAiEnrichment { get; set; } = true;

	/// <summary>Maximum documents to enrich in the post-index AI batch per run. <see langword="null"/> uses the shared default (100).</summary>
	public int? MaxAiDocs { get; set; }

	/// <summary>Optional wall-clock limit for the post-index AI phase. <see langword="null"/> means no limit.</summary>
	public TimeSpan? MaxAiTime { get; set; }
}
