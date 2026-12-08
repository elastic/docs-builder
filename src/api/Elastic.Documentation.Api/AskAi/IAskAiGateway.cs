// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Api.AskAi;

/// <summary>Response from the AI gateway.</summary>
/// <param name="Stream">The SSE response stream. Agent Builder reports the conversation ID in the stream.</param>
public record AskAiGatewayResponse(Stream Stream);

/// <summary>A question for Ask AI.</summary>
/// <param name="Message">The question, in plain language.</param>
/// <param name="ConversationId">The conversation to continue, from an earlier <c>conversation_start</c> event; null starts a new one.</param>
public record AskAiRequest(string Message, Guid? ConversationId);

public interface IAskAiService
{
	Task<AskAiGatewayResponse> AskAi(AskAiRequest askAiRequest, Cancel ctx = default);
}
