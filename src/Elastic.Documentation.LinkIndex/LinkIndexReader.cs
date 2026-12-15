// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Links;

namespace Elastic.Documentation.LinkIndex;

public class Aws3LinkIndexReader(
	IAmazonS3 s3Client,
	string bucketName = "elastic-docs-link-index",
	string registryKey = "link-index.json"
) : ILinkIndexReader
{
	// <summary>
	// Using <see cref="AnonymousAWSCredentials"/> to access the link index
	// allows reading from the link index without the need to provide AWS credentials.
	// </summary>
	public static Aws3LinkIndexReader CreateAnonymous()
	{
		var credentials = new AnonymousAWSCredentials();
		var config = new AmazonS3Config { RegionEndpoint = Amazon.RegionEndpoint.USEast2 };
		var s3Client = new AmazonS3Client(credentials, config);
		return new AwsS3LinkIndexReaderWriter(s3Client);
	}

	public async Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default)
	{
		var getObjectRequest = new GetObjectRequest { BucketName = bucketName, Key = registryKey };
		var getObjectResponse = await s3Client.GetObjectAsync(getObjectRequest, cancellationToken);
		await using var stream = getObjectResponse.ResponseStream;
		return LinkLoader.ReadRegistry(await ReadTextAsync(stream, cancellationToken), registryKey, getObjectResponse.ETag);
	}
	public async Task<LinkManifest> GetRepositoryLinks(string key, Cancel cancellationToken)
	{
		var getObjectRequest = new GetObjectRequest { BucketName = bucketName, Key = key };
		var getObjectResponse = await s3Client.GetObjectAsync(getObjectRequest, cancellationToken);
		await using var stream = getObjectResponse.ResponseStream;
		return LinkLoader.ReadManifest(await ReadTextAsync(stream, cancellationToken), key);
	}

	// UTF-8 only, as the stream parser read it: no UTF-16/UTF-32 BOM sniffing, and bytes that are not UTF-8 fail as malformed JSON
	private static async Task<string> ReadTextAsync(Stream stream, Cancel cancellationToken)
	{
		using var reader = new StreamReader(
			stream,
			new UTF8Encoding(true, throwOnInvalidBytes: true),
			detectEncodingFromByteOrderMarks: false
		);
		try
		{
			return await reader.ReadToEndAsync(cancellationToken);
		}
		catch (DecoderFallbackException e)
		{
			throw new JsonException("The JSON is not valid UTF-8.", e);
		}
	}

	public string RegistryUrl { get; } = $"https://{bucketName}.s3.{s3Client.Config.RegionEndpoint.SystemName}.amazonaws.com/{registryKey}";
}
