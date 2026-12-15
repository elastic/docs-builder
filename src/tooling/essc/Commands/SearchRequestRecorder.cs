// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using System.Text.Json.Nodes;
using Elastic.Transport;

namespace Elastic.SiteSearch.Cli.Commands;

/// <summary>
/// A request invoker that never touches the network: it keeps the body of every request the client sends and answers each with an
/// empty, valid <c>_search</c> response. Running the real search code against it yields the exact request the site would send.
/// </summary>
internal sealed class SearchRequestRecorder : IRequestInvoker
{
	private const string EmptySearchResponse =
		"""{"took":1,"timed_out":false,"_shards":{"total":1,"successful":1,"skipped":0,"failed":0},"hits":{"total":{"value":0,"relation":"eq"},"max_score":null,"hits":[]}}""";

	private readonly InMemoryRequestInvoker _inner = new(
		Encoding.UTF8.GetBytes(EmptySearchResponse),
		200,
		null,
		"application/json",
		new Dictionary<string, IEnumerable<string>> { ["x-elastic-product"] = ["Elasticsearch"] }
	);

	private readonly List<RecordedRequest> _requests = [];

	/// <summary>The transport configuration that serialises request bodies. Set once the client exists.</summary>
	public ITransportConfiguration? Configuration { get; set; }

	/// <summary>The requests seen so far, in the order they were sent.</summary>
	public IReadOnlyList<RecordedRequest> Requests => _requests;

	public ResponseFactory ResponseFactory => _inner.ResponseFactory;

	public TResponse Request<TResponse>(
		Endpoint endpoint,
		BoundConfiguration boundConfiguration,
		PostData? postData
	) where TResponse : TransportResponse, new()
	{
		Record(endpoint, postData);
		return _inner.Request<TResponse>(endpoint, boundConfiguration, postData);
	}

	public Task<TResponse> RequestAsync<TResponse>(
		Endpoint endpoint,
		BoundConfiguration boundConfiguration,
		PostData? postData,
		Cancel cancellationToken
	) where TResponse : TransportResponse, new()
	{
		Record(endpoint, postData);
		return _inner.RequestAsync<TResponse>(endpoint, boundConfiguration, postData, cancellationToken);
	}

	public void Dispose() => ((IDisposable)_inner).Dispose();

	private void Record(Endpoint endpoint, PostData? postData)
	{
		JsonNode? body = null;
		if (postData is not null && Configuration is not null)
		{
			using var stream = new MemoryStream();
			postData.Write(stream, Configuration, disableDirectStreaming: false);
			if (stream.Length > 0)
				body = JsonNode.Parse(stream.ToArray());
		}
		_requests.Add(new RecordedRequest(endpoint.PathAndQuery, body));
	}
}

/// <summary>One request the client sent: where, and the JSON body.</summary>
internal sealed record RecordedRequest(string PathAndQuery, JsonNode? Body);
