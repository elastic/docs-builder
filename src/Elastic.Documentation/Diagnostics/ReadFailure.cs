// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Diagnostics;

/// <summary>
/// The exceptions that mean one file could not be read or parsed: <see cref="IOException"/>, <see cref="UnauthorizedAccessException"/>,
/// a YAML parse error and whatever else a deserializer throws on malformed input. Cancellation and a runtime that is failing are never
/// one of them, so a <c>catch (Exception ex) when (ReadFailure.Matches(ex))</c> reports the file and leaves those to propagate.
/// </summary>
public static class ReadFailure
{
	public static bool Matches(Exception ex) => ex is not (OperationCanceledException or OutOfMemoryException or StackOverflowException);
}
