// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Changelog.Reconciliation;

/// <summary>The note paths an existing notes index lists.</summary>
public sealed record IndexedNotePaths(HashSet<string> Paths);

/// <summary>There is no index at the key: a legacy repo that only has the version-union index.</summary>
public sealed record NoNotesIndex;

/// <summary>The index exists but holds no usable body (it is unparsable, or the JSON literal <c>null</c>). It is not "no index".</summary>
public sealed record UnreadableNotesIndex(UnreadableObject Problem);

/// <summary>What reading a notes index for its note paths found. An unreadable index is a case of its own, never a legacy repo.</summary>
public readonly union NotesIndexPaths(IndexedNotePaths, NoNotesIndex, UnreadableNotesIndex);

/// <summary>The index was stamped (or needed no change, or does not exist yet).</summary>
public sealed record StampDone;

/// <summary>The index exists but could not be read, so nothing was written to it.</summary>
public sealed record StampSkipped(UnreadableObject Problem);

/// <summary>The outcome of stamping <c>bundle_seq</c> onto an index.</summary>
public readonly union StampOutcome(StampDone, StampSkipped);
