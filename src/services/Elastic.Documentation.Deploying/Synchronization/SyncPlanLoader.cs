// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;

namespace Elastic.Documentation.Deploying.Synchronization;

/// <summary>A persisted sync plan that was read.</summary>
public sealed record SyncPlanLoaded(SyncPlan Plan);

/// <summary>A persisted sync plan that is not valid JSON for a plan, with what the reader found wrong.</summary>
public sealed record SyncPlanMalformed(string Problem);

/// <summary>What reading a persisted sync plan makes of it: the plan or the reason it cannot be used.</summary>
public readonly union SyncPlanLoad(SyncPlanLoaded, SyncPlanMalformed);

/// <summary>Reads a persisted sync plan so that a malformed file is a finding to report rather than an exception.</summary>
public static class SyncPlanLoader
{
	public static SyncPlanLoad Load(string json)
	{
		try
		{
			return new SyncPlanLoaded(SyncPlan.Deserialize(json));
		}
		catch (JsonException e)
		{
			return new SyncPlanMalformed(e.Message);
		}
	}
}
