#if DEBUG
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	internal delegate bool AgentIntentFactory(
		JObject args, string causalKey, out string error);

	internal sealed class AgentActionDescriptor
	{
		private readonly AgentIntentFactory _intentFactory;
		private readonly JObject _argsSchema;

		internal AgentActionDescriptor(
			string name,
			string proposalId,
			Type submissionType,
			JObject argsSchema,
			IReadOnlyList<string> requiredArguments,
			string description,
			AgentIntentFactory intentFactory)
		{
			Name = name ?? throw new ArgumentNullException(nameof(name));
			// Carried per entry rather than read off the one action the bridge
			// happened to dispatch by hand: the reply names the contract the
			// caller's proposal was queued under, and a second action with the
			// first one's contract id in its receipt is a lie.
			ProposalId = string.IsNullOrWhiteSpace(proposalId)
				? throw new ArgumentException(
					"A typed action must name its proposal contract.",
					nameof(proposalId))
				: proposalId;
			SubmissionType = submissionType
				?? throw new ArgumentNullException(nameof(submissionType));
			_argsSchema = argsSchema ?? throw new ArgumentNullException(nameof(argsSchema));
			RequiredArguments = requiredArguments
				?? throw new ArgumentNullException(nameof(requiredArguments));
			Description = description ?? string.Empty;
			_intentFactory = intentFactory
				?? throw new ArgumentNullException(nameof(intentFactory));
		}

		internal string Name { get; }
		internal string ProposalId { get; }
		internal Type SubmissionType { get; }
		internal string SubmissionKind => "ProposalIntent";
		internal bool Available => true;
		internal string UnavailableReason => string.Empty;
		internal IReadOnlyList<string> RequiredArguments { get; }
		internal string Description { get; }
		internal JObject ArgsSchema => (JObject)_argsSchema.DeepClone();

		internal bool TrySubmitIntent(
			JObject args, string causalKey, out string error)
			=> _intentFactory(args, causalKey, out error);
	}
}
#endif
