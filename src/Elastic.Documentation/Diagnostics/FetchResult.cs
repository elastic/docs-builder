// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;

namespace Elastic.Documentation.Diagnostics;

/// <summary>What a fetch returned.</summary>
public sealed record Fetched<T>(T Value);

/// <summary>
/// The server says the resource does not exist (HTTP 404). Not a failure: a caller decides what no resource means. <paramref name="Description"/> says what is
/// missing and where, in plain words, for a caller that reports it.
/// </summary>
public sealed record NotFound(string Description);

/// <summary>
/// The fetch gave no answer about the resource: a transport error, a timeout, a status other than success or 404, or a body that could not be read.
/// <paramref name="Reason"/> names the URL and the cause, in plain words. A failed fetch says nothing about whether the resource exists, so a caller never
/// treats it as <see cref="NotFound"/>, and never writes or overwrites on the strength of it. <see cref="Status"/> is the HTTP status the server
/// answered with, when it answered, so a retry policy reads it rather than the text.
/// </summary>
public sealed record Failed(string Reason)
{
	public HttpStatusCode? Status { get; init; }
}

/// <summary>
/// The outcome of fetching something over HTTP: <see cref="Fetched{T}"/>, <see cref="NotFound"/> when the server says it does not exist, or
/// <see cref="Failed"/> when there is no answer. Fetchers return this instead of a nullable payload, a bool plus an out value or a tuple, so a caller
/// cannot take "failed" for "absent". Cancellation by the caller's token is not a case: it still throws <see cref="OperationCanceledException"/>.
/// A caller that treats two cases alike says so in its own match arm. A <c>default</c> value holds no case.
/// </summary>
public readonly union FetchResult<T>(Fetched<T>, NotFound, Failed);
