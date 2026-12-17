// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Documentation.Http;

/// <summary>
/// The one place that turns an HTTP exchange into a <see cref="FetchResult{T}"/>. The cause it puts in <see cref="Failed.Reason"/> and
/// <see cref="NotFound.Description"/> is the HTTP client's own message; a fetcher wraps it with the URL and what it was fetching.
/// </summary>
public static class HttpFetch
{
	/// <summary>
	/// Sends <paramref name="request"/> and reads the body as text. A 404 is <see cref="NotFound"/>; every other non-success status, a transport
	/// error, a timeout of the client (its token was not cancelled) and an unreadable body are <see cref="Failed"/>.
	/// </summary>
	/// <exception cref="OperationCanceledException">The caller's token was cancelled.</exception>
	public static async Task<FetchResult<string>> GetStringAsync(HttpClient client, HttpRequestMessage request, Cancel ctx)
	{
		try
		{
			using var response = await client.SendAsync(request, ctx).ConfigureAwait(false);
			if (response.StatusCode == HttpStatusCode.NotFound)
				return new NotFound(StatusMessage(response));
			_ = response.EnsureSuccessStatusCode();
			return new Fetched<string>(await response.Content.ReadAsStringAsync(ctx).ConfigureAwait(false));
		}
		catch (Exception ex) when (IsFailure(ex, ctx))
		{
			return FailedOf(ex);
		}
	}

	/// <summary>
	/// Opens the body of <paramref name="uri"/> as a stream, as <see cref="HttpClient.GetStreamAsync(Uri, Cancel)"/> does. The classification is that of
	/// <see cref="GetStringAsync"/>; an error while the caller later reads the stream is the caller's.
	/// </summary>
	/// <exception cref="OperationCanceledException">The caller's token was cancelled.</exception>
	public static async Task<FetchResult<Stream>> GetStreamAsync(HttpClient client, Uri uri, Cancel ctx)
	{
		try
		{
			return new Fetched<Stream>(await client.GetStreamAsync(uri, ctx).ConfigureAwait(false));
		}
		catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			return new NotFound(ex.Message);
		}
		catch (Exception ex) when (IsFailure(ex, ctx))
		{
			return FailedOf(ex);
		}
	}

	private static Failed FailedOf(Exception ex) => new(ex.Message) { Status = (ex as HttpRequestException)?.StatusCode };

	/// <summary>The message the HTTP client gives for a non-success status, for a status that is not thrown.</summary>
	public static string StatusMessage(HttpResponseMessage response) =>
		$"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}).";

	/// <summary>
	/// Whether <paramref name="exception"/> is a failed fetch rather than the caller cancelling. A client timeout surfaces as a
	/// <see cref="TaskCanceledException"/> while the caller's token is not cancelled: that is a failure.
	/// </summary>
	public static bool IsFailure(Exception exception, Cancel ctx) =>
		exception is not OperationCanceledException || !ctx.IsCancellationRequested;
}
