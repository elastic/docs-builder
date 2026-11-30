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
	public static string DeriveId(Guid key, string pageUrl) =>
		Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes($"page-feedback/v1\n{key:D}\n{pageUrl}")));

	// Clients that predate feedbackKey send their key as the id in the path, where request logs can still record it.
	public static PageFeedbackRecord From(Guid feedbackId, PageFeedbackRequest request) =>
		new(
			DeriveId(request.FeedbackKey ?? feedbackId, request.PageUrl),
			request.PageUrl,
			request.PageTitle,
			request.Reaction,
			request.Reasons is null or [] ? null : request.Reasons,
			request.ReasonSetVersion,
			string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim()
		);
}
