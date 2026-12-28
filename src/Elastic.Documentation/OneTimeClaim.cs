// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation;

/// <summary>A job that several builds share and only one of them does: the first to claim it.</summary>
public sealed class OneTimeClaim
{
	private int _claimed;

	/// <summary>True for the first caller and false for every later one, whichever thread they run on.</summary>
	public bool TryClaim() => Interlocked.Exchange(ref _claimed, 1) == 0;
}
