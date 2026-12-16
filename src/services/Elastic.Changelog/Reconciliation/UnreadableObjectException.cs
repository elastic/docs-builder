// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Diagnostics;

namespace Elastic.Changelog.Reconciliation;

/// <summary>
/// An object a reconcile depends on exists but could not be read or parsed. The reconcile stops before it writes anything on the
/// strength of the read, and the caller fails the SQS message so the event is redelivered; reconciles rebuild from current state, so
/// the retry converges once the object is readable.
/// </summary>
public sealed class UnreadableObjectException(string message) : Exception(message)
{
	public static UnreadableObjectException For(string bucket, string key, IReadOnlyList<Diagnostic> findings, string consequence)
	{
		var reason = findings.Count == 0 ? "no reason reported" : string.Join("; ", findings.Select(f => f.Message));
		return new UnreadableObjectException($"Could not read s3://{bucket}/{key}: {reason}. {consequence}");
	}
}

/// <summary>
/// An <see cref="UnreadableObjectException"/> that stopped the amend reconcile after some products had already changed their
/// amend-notes sidecar. The caller refreshes <see cref="ChangedProducts"/> registries, then fails the message.
/// </summary>
public sealed class AmendReconcileAbortedException(
	IReadOnlyCollection<string> changedProducts,
	UnreadableObjectException inner
) : Exception(inner.Message, inner)
{
	public IReadOnlyCollection<string> ChangedProducts { get; } = [.. changedProducts];
}
