// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Serialization;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// The link index bucket of a <see cref="FakeWorld"/>, served the way S3 serves it: <c>GET https://{bucket}.s3.{region}.amazonaws.com/link-index.json</c> and one
/// <c>links.json</c> per repository. <see cref="CreateReader"/> is the real <see cref="Aws3LinkIndexReader"/> over a real S3 client whose HTTP
/// goes to <see cref="Handler"/>, so the request signing, the response parsing and the UTF-8 handling run as in production. Unlike
/// <c>FakeLinkIndexReader</c>, which skips all of that, this finds a world whose link files do not survive the wire.
/// </summary>
public sealed class FakeLinkIndex
{
	public const string Bucket = "elastic-docs-link-index";

	private readonly Dictionary<string, string> _objects = [with(StringComparer.Ordinal)];

	private FakeLinkIndex() { }

	/// <summary>The bucket keys, as the registry lists them.</summary>
	public IReadOnlyCollection<string> Keys => _objects.Keys;

	public static FakeLinkIndex For(FakeWorld world)
	{
		var index = new FakeLinkIndex();
		index._objects["link-index.json"] = LinkJson.Serialize(world.Content.LinkRegistry());
		foreach (var (path, manifest) in world.Content.LinkManifests())
			index._objects[path] = LinkJson.Serialize(manifest);
		return index;
	}

	/// <summary>Answers S3 object reads from the bucket and records the keys asked for.</summary>
	public Handler CreateHandler() => new(_objects);

	/// <summary>The production reader over a real S3 client that talks to <paramref name="handler"/>.</summary>
	public static Aws3LinkIndexReader CreateReader(Handler handler)
	{
		var config = new AmazonS3Config
		{
			RegionEndpoint = Amazon.RegionEndpoint.USEast2,
			HttpClientFactory = new HandlerHttpClientFactory(handler)
		};
		return new Aws3LinkIndexReader(new AmazonS3Client(new AnonymousAWSCredentials(), config), Bucket);
	}

	private sealed class HandlerHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
	{
		public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);

		public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
	}

	public sealed class Handler(IReadOnlyDictionary<string, string> objects) : HttpMessageHandler
	{
		private readonly List<string> _requests = [];

		/// <summary>The bucket keys asked for, in order.</summary>
		public IReadOnlyList<string> RequestedKeys
		{
			get
			{
				lock (_requests)
					return [.. _requests];
			}
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancellationToken)
		{
			// virtual-hosted style, as the reader's region endpoint gives it: {bucket}.s3.{region}.amazonaws.com/{key}
			if (!request.RequestUri!.Host.StartsWith($"{Bucket}.", StringComparison.Ordinal))
				return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

			var key = Uri.UnescapeDataString(request.RequestUri.AbsolutePath).TrimStart('/');
			lock (_requests)
				_requests.Add(key);
			if (!objects.TryGetValue(key, out var content))
				return Task.FromResult(NotFound(key));

			var response = new HttpResponseMessage(HttpStatusCode.OK)
			{
				Content = new StringContent(content, new UTF8Encoding(false), "application/json")
			};
			response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"fake-etag\"");
			return Task.FromResult(response);
		}

		private static HttpResponseMessage NotFound(string key) =>
			new(HttpStatusCode.NotFound)
			{
				Content = new StringContent(
					$"<?xml version=\"1.0\" encoding=\"UTF-8\"?><Error><Code>NoSuchKey</Code><Message>The specified key does not exist.</Message><Key>{key}</Key></Error>",
					Encoding.UTF8,
					"application/xml"
				)
			};
	}
}
