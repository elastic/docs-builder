// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Elastic.Documentation.Api.PageFeedback;

public interface IPageFeedbackService
{
	Task<bool> UpsertFeedbackAsync(PageFeedbackRecord record, CancellationToken ctx);
}

public record PageFeedbackRecord(
	string FeedbackId,
	string PageUrl,
	string PageTitle,
	PageFeedbackReaction Reaction,
	IReadOnlyList<PageFeedbackReason>? Reasons,
	int? ReasonSetVersion,
	string? Comment
)
{
	// Whoever knows the key can replace the feedback, so the API neither stores nor logs it: the record's id is a
	// one-way hash of it. The page is part of the hash, so a key can't replace feedback on another page.
	public static string IdForKey(Guid feedbackKey, string pageUrl) => DeriveId("key", feedbackKey, pageUrl);

	// Clients that predate feedbackKey send their key as the id in the path, where request logs can still record it.
	// It hashes apart from a feedbackKey, so an id read from a request URL is of no use as a feedbackKey.
	public static string IdForPathId(Guid feedbackId, string pageUrl) => DeriveId("path", feedbackId, pageUrl);

	private static string DeriveId(string kind, Guid key, string pageUrl) =>
		Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes($"page-feedback/v1/{kind}\n{key:D}\n{pageUrl}")));

	// The deprecated route with the id in the path.
	public static PageFeedbackRecord From(Guid feedbackId, PageFeedbackRequest request) =>
		request.FeedbackKey is { } feedbackKey ? FromKey(feedbackKey, request) : Create(IdForPathId(feedbackId, request.PageUrl), request);

	public static PageFeedbackRecord FromKey(Guid feedbackKey, PageFeedbackRequest request) =>
		Create(IdForKey(feedbackKey, request.PageUrl), request);

	private static PageFeedbackRecord Create(string feedbackId, PageFeedbackRequest request) =>
		new(
			feedbackId,
			request.PageUrl,
			request.PageTitle,
			request.Reaction,
			request.Reasons is null or [] ? null : request.Reasons,
			request.ReasonSetVersion,
			string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim()
		);
}
