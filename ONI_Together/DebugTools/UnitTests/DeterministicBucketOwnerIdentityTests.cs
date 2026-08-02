using System.Collections.Generic;
using ONI_Together.Patches.GamePatches;

namespace ONI_Together.DebugTools.UnitTests
{
    public static class DeterministicBucketOwnerIdentityTests
    {
        [UnitTest(
            name: "SIM owner path segments are semantic and unambiguous",
            category: "Determinism")]
        public static UnitTestResult SemanticPathSegmentsAreUnambiguous()
        {
            bool first = DeterministicLoadBalancedRegistration
                .TryCanonicalChildPathSegment(
                    "Pickupable",
                    "States|Primary",
                    out string original);
            bool repeated = DeterministicLoadBalancedRegistration
                .TryCanonicalChildPathSegment(
                    "Pickupable",
                    "States|Primary",
                    out string afterUnrelatedSibling);
            bool differentTag = DeterministicLoadBalancedRegistration
                .TryCanonicalChildPathSegment(
                    "DisplayOnly",
                    "States|Primary",
                    out string tagVariant);
            bool differentName = DeterministicLoadBalancedRegistration
                .TryCanonicalChildPathSegment(
                    "Pickupable",
                    "States",
                    out string nameVariant);
            bool rejectsMissingName =
                !DeterministicLoadBalancedRegistration
                    .TryCanonicalChildPathSegment(
                        "Pickupable",
                        string.Empty,
                        out _);
            var forward = new List<KeyValuePair<string, string>>
            {
                new("Unrelated", "Before"),
                new("Pickupable", "States|Primary"),
                new("Unrelated", "After"),
            };
            var reversed = new List<KeyValuePair<string, string>>
            {
                new("Unrelated", "After"),
                new("Pickupable", "States|Primary"),
                new("Unrelated", "Before"),
            };
            bool uniqueForward = DeterministicLoadBalancedRegistration
                .TrySelectUniqueChildPathSegment(
                    "Pickupable",
                    "States|Primary",
                    forward,
                    out string selectedForward);
            bool uniqueReversed = DeterministicLoadBalancedRegistration
                .TrySelectUniqueChildPathSegment(
                    "Pickupable",
                    "States|Primary",
                    reversed,
                    out string selectedReversed);
            var dynamicallyColliding =
                new List<KeyValuePair<string, string>>
                {
                    new("Pickupable", "States|Primary"),
                };
            bool uniqueBeforeDynamicCollision =
                DeterministicLoadBalancedRegistration
                    .TrySelectUniqueChildPathSegment(
                        "Pickupable",
                        "States|Primary",
                        dynamicallyColliding,
                        out _);
            dynamicallyColliding.Add(
                new KeyValuePair<string, string>(
                    "Pickupable", "States|Primary"));
            bool rejectsCollision =
                !DeterministicLoadBalancedRegistration
                    .TrySelectUniqueChildPathSegment(
                        "Pickupable",
                        "States|Primary",
                        dynamicallyColliding,
                        out _);
            bool distinguishesTag =
                DeterministicLoadBalancedRegistration
                    .TrySelectUniqueChildPathSegment(
                        "Pickupable",
                        "States|Primary",
                        new[]
                        {
                            new KeyValuePair<string, string>(
                                "Pickupable", "States|Primary"),
                            new KeyValuePair<string, string>(
                                "DisplayOnly", "States|Primary"),
                        },
                        out string selectedByTag);

            return first && repeated && differentTag && differentName
                   && original == afterUnrelatedSibling
                   && original != tagVariant
                   && original != nameVariant
                   && rejectsMissingName
                   && uniqueForward
                   && uniqueReversed
                   && selectedForward == selectedReversed
                   && selectedForward == original
                   && uniqueBeforeDynamicCollision
                   && rejectsCollision
                   && distinguishesTag
                   && selectedByTag == original
                ? UnitTestResult.Pass(
                    "Path identity length-encodes prefab tag and name, ignores unrelated sibling order, and rejects a duplicate semantic sibling before admission")
                : UnitTestResult.Fail(
                    $"Semantic path identity drifted: first={first},"
                    + $"repeat={repeated},tag={differentTag},"
                    + $"name={differentName},missing={rejectsMissingName},"
                    + $"forward={uniqueForward},reverse={uniqueReversed},"
                    + $"beforeCollision={uniqueBeforeDynamicCollision},"
                    + $"collision={rejectsCollision},"
                    + $"tagUnique={distinguishesTag}");
        }

        [UnitTest(
            name: "SIM state-machine owner identity uses type and serialization suffix",
            category: "Determinism")]
        public static UnitTestResult StateMachineIdentityUsesSuffix()
        {
            bool first = DeterministicLoadBalancedRegistration
                .TryCanonicalStateMachineIdentity(
                    "Game.StateMachine",
                    "primary",
                    out string primary);
            bool repeated = DeterministicLoadBalancedRegistration
                .TryCanonicalStateMachineIdentity(
                    "Game.StateMachine",
                    "primary",
                    out string primaryAgain);
            bool differentSuffix = DeterministicLoadBalancedRegistration
                .TryCanonicalStateMachineIdentity(
                    "Game.StateMachine",
                    "secondary",
                    out string secondary);
            bool differentType = DeterministicLoadBalancedRegistration
                .TryCanonicalStateMachineIdentity(
                    "Game.OtherStateMachine",
                    "primary",
                    out string otherType);
            bool boundaryLeft = DeterministicLoadBalancedRegistration
                .TryCanonicalStateMachineIdentity(
                    "Game|StateMachine",
                    "primary",
                    out string left);
            bool boundaryRight = DeterministicLoadBalancedRegistration
                .TryCanonicalStateMachineIdentity(
                    "Game",
                    "StateMachine|primary",
                    out string right);
            bool rejectsMissingType =
                !DeterministicLoadBalancedRegistration
                    .TryCanonicalStateMachineIdentity(
                        string.Empty,
                        "primary",
                        out _);
            bool firstComponent =
                DeterministicLoadBalancedRegistration
                    .TryCanonicalComponentIdentity(
                        "ElementConverter",
                        0,
                        out string componentZero);
            bool repeatedComponent =
                DeterministicLoadBalancedRegistration
                    .TryCanonicalComponentIdentity(
                        "ElementConverter",
                        0,
                        out string componentZeroAgain);
            bool secondComponent =
                DeterministicLoadBalancedRegistration
                    .TryCanonicalComponentIdentity(
                        "ElementConverter",
                        1,
                        out string componentOne);
            bool otherComponentType =
                DeterministicLoadBalancedRegistration
                    .TryCanonicalComponentIdentity(
                        "PassiveElementConsumer",
                        0,
                        out string otherComponent);
            bool rejectsComponentType =
                !DeterministicLoadBalancedRegistration
                    .TryCanonicalComponentIdentity(
                        string.Empty,
                        0,
                        out _);
            bool rejectsComponentOrdinal =
                !DeterministicLoadBalancedRegistration
                    .TryCanonicalComponentIdentity(
                        "ElementConverter",
                        -1,
                        out _);
            bool firstOwner =
                DeterministicLoadBalancedRegistration
                    .TryCanonicalStateMachineOwnerIdentity(
                        "root|component|" + componentZero,
                        "ElementConverter+StatesInstance",
                        string.Empty,
                        out string firstOwnerIdentity);
            bool secondOwner =
                DeterministicLoadBalancedRegistration
                    .TryCanonicalStateMachineOwnerIdentity(
                        "root|component|" + componentOne,
                        "ElementConverter+StatesInstance",
                        string.Empty,
                        out string secondOwnerIdentity);

            return first && repeated && differentSuffix && differentType
                   && boundaryLeft && boundaryRight
                   && primary == primaryAgain
                   && primary != secondary
                   && primary != otherType
                   && left != right
                   && rejectsMissingType
                   && firstComponent
                   && repeatedComponent
                   && secondComponent
                   && otherComponentType
                   && componentZero == componentZeroAgain
                   && componentZero != componentOne
                   && componentZero != otherComponent
                   && rejectsComponentType
                   && rejectsComponentOrdinal
                   && firstOwner
                   && secondOwner
                   && firstOwnerIdentity != secondOwnerIdentity
                ? UnitTestResult.Pass(
                    "State-machine ownership is stable by master component type/slot and distinguishes same-type masters, suffixes, types, and field boundaries")
                : UnitTestResult.Fail(
                    $"State-machine identity drifted: first={first},"
                    + $"repeat={repeated},suffix={differentSuffix},"
                    + $"type={differentType},boundary={boundaryLeft && boundaryRight},"
                    + $"missing={rejectsMissingType},"
                    + $"component={firstComponent && repeatedComponent
                    && secondComponent && otherComponentType},"
                    + $"componentStable={componentZero == componentZeroAgain},"
                    + $"componentDistinct={componentZero != componentOne
                    && componentZero != otherComponent},"
                    + $"componentRejects={rejectsComponentType
                    && rejectsComponentOrdinal},"
                    + $"owners={firstOwner && secondOwner
                    && firstOwnerIdentity != secondOwnerIdentity}");
        }
    }
}
