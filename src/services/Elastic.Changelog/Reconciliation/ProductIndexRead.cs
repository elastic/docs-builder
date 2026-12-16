// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Changelog.Reconciliation;

/// <summary>The note paths an existing notes index lists.</summary>
public sealed record IndexedNotePaths(HashSet<string> Paths);

/// <summary>There is no index at the key: a legacy repo that only has the version-union index.</summary>
public sealed record NoNotesIndex;

/// <summary>
/// What reading a notes index for its note paths found. Only a missing index is a case of its own: an index that exists but cannot be
/// read throws, so the event is redelivered.
/// </summary>
public readonly union NotesIndexPaths(IndexedNotePaths, NoNotesIndex);
