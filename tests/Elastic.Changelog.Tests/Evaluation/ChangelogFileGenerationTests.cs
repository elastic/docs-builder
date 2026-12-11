// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Actions.Core.Services;
using AwesomeAssertions;
using Elastic.Changelog.Creation;
using Elastic.Changelog.Evaluation;
using Elastic.Documentation;
using FakeItEasy;

namespace Elastic.Changelog.Tests.Evaluation;

public class ChangelogFileGenerationTests
{
	private static ChangelogFileGenerateState NewState() =>
		new()
		{
			Evaluate = new EvaluatePrArguments
			{
				Config = "changelog.yml",
				Owner = "o",
				Repo = "r",
				PrNumber = 7,
				PrTitle = "t",
				PrLabels = [],
				HeadRef = "h",
				HeadSha = "s"
			},
			Create = new CreateChangelogArguments
			{
				Owner = "o",
				Repo = "r",
				Concise = true,
				Areas = [],
				Issues = [],
				Products = []
			},
			Prepare = new PrepareArtifactArguments
			{
				StagingDir = "a",
				OutputDir = "b",
				EvaluateStatus = "",
				GenerateOutcome = "skipped",
				PrNumber = 7,
				HeadRef = "h",
				HeadSha = "s",
				Config = "changelog.yml"
			}
		};

	[Test]
	public async Task CapturingCoreService_SetOutput_RecordsAndForwards()
	{
		var inner = A.Fake<ICoreService>();
		var state = NewState();
		var core = new CapturingCoreService(inner, state.Outputs);

		await core.SetOutputAsync("should-generate", true);
		await core.SetOutputAsync("title", "Fix it");

		state.ShouldGenerate.Should().BeTrue();
		state.Outputs["title"].Should().Be("Fix it");
		A.CallTo(inner).Where(c => c.Method.Name == nameof(ICoreService.SetOutputAsync)).MustHaveHappenedTwiceExactly();
	}

	[Test]
	public void ShouldGenerate_NoOutput_IsFalse() => NewState().ShouldGenerate.Should().BeFalse();

	[Test]
	public void PrepareWithOutputs_CarriesEvaluationOutputsAndOutcome()
	{
		var state = NewState();
		state.Outputs["status"] = "proceed";
		state.Outputs["label-table"] = "tbl";
		state.GenerateOutcome = "success";

		var prepare = state.PrepareWithOutputs();

		prepare.EvaluateStatus.Should().Be("proceed");
		prepare.GenerateOutcome.Should().Be("success");
		prepare.LabelTable.Should().Be("tbl");
	}

	[Test]
	public void OutputsEnvironment_ChangelogNames_ComeFromOutputsOthersFromInner()
	{
		var inner = A.Fake<IEnvironmentVariables>();
		_ = A.CallTo(() => inner.GetEnvironmentVariable("HOME")).Returns("/home/x");
		var env = new ChangelogOutputsEnvironment(
			inner,
			new Dictionary<string, string> { ["title"] = "Fix it", ["type"] = "bug-fix" },
			7,
			"o",
			"r"
		);

		env.GetEnvironmentVariable("CHANGELOG_TITLE").Should().Be("Fix it");
		env.GetEnvironmentVariable("CHANGELOG_TYPE").Should().Be("bug-fix");
		env.GetEnvironmentVariable("CHANGELOG_PR_NUMBER").Should().Be("7");
		env.GetEnvironmentVariable("CHANGELOG_IMPACT").Should().BeEmpty();
		env.GetEnvironmentVariable("HOME").Should().Be("/home/x");
	}
}
