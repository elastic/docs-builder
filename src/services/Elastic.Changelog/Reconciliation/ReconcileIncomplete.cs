// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Diagnostics;

namespace Elastic.Changelog.Reconciliation;

/// <summary>An object a reconcile depends on that exists but could not be read or parsed.</summary>
public sealed record UnreadableObject(string Bucket, string Key, string Reason)
{
	public static UnreadableObject From(string bucket, string key, IReadOnlyList<Diagnostic> findings) =>
		new(bucket, key, findings.Count == 0 ? "no reason reported" : string.Join("; ", findings.Select(f => f.Message)));

	public override string ToString() => $"s3://{Bucket}/{Key} ({Reason})";
}

/// <summary>
/// A reconcile wrote everything it safely could, but one or more objects could not be read. Each unreadable object is isolated: nothing
/// is written from it, what the registry or index already holds for it stays as it is, and every other item is reconciled. The caller
/// fails the SQS message after the safe writes, so the event is redelivered (and reaches the DLQ if the object never heals).
/// </summary>
public sealed class ReconcileIncompleteException(
	string scope,
	IReadOnlyList<UnreadableObject> unreadable,
	IReadOnlyCollection<string>? changedProducts = null
) : Exception(Describe(scope, unreadable))
{
	public IReadOnlyList<UnreadableObject> Unreadable { get; } = unreadable;

	/// <summary>Products whose amend-notes sidecar changed before the reconcile finished; their registries still need a rebuild.</summary>
	public IReadOnlyCollection<string> ChangedProducts { get; } = [.. changedProducts ?? []];

	private static string Describe(string scope, IReadOnlyList<UnreadableObject> unreadable) =>
		$"Reconcile of {scope} wrote everything that could be written, but {unreadable.Count} object(s) could not be read and were left untouched: "
			+ string.Join("; ", unreadable.Take(5))
			+ (unreadable.Count > 5 ? $"; and {unreadable.Count - 5} more" : string.Empty)
			+ ". The message is redelivered; the reconcile converges once they are readable.";
}
