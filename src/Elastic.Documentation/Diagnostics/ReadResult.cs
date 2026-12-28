// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Diagnostics;

/// <summary>A source that does not exist. Not an error: a caller decides what no source means.</summary>
public sealed record Missing;

/// <summary>
/// The outcome of reading a source that may legitimately not exist (an object in a bucket, a file the previous step may not have written):
/// <see cref="Loaded{T}"/>, <see cref="Missing"/>, or <see cref="Unreadable{T}"/> when it exists but could not be read. A caller that
/// treats the last two alike says so in its own match arm. Use <see cref="LoadResult{T}"/> when a missing source is not a case of its own.
/// </summary>
public readonly union ReadResult<T>(Loaded<T>, Missing, Unreadable<T>) where T : class;
