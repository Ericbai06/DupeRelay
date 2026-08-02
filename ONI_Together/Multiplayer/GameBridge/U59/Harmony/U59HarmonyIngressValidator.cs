using System;
using System.Linq;
using System.Reflection;
using ONI_Together.Multiplayer.Common.Syncing;

namespace ONI_Together.Multiplayer.GameBridge.U59.Harmony
{
    public sealed class U59HarmonyIngressValidator
    {
        private readonly U59HarmonyTargetCatalog _catalog;

        public U59HarmonyIngressValidator(U59HarmonyTargetCatalog catalog)
            => _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));

        public RegistrationValidationResult Validate(
            string targetId,
            SyncMethodDescriptor descriptor)
        {
            if (string.IsNullOrWhiteSpace(targetId))
                return RegistrationValidationResult.Invalid(
                    "U59 Harmony target id is required.");
            if (descriptor == null)
                return RegistrationValidationResult.Invalid(
                    "Harmony ingress descriptor is required.");
            try
            {
                _catalog.RequireIngressTarget(targetId);
            }
            catch (InvalidOperationException error)
            {
                return RegistrationValidationResult.Invalid(error.Message);
            }
            MethodInfo method;
            try
            {
                method = _catalog.Get(targetId);
            }
            catch (InvalidOperationException error)
            {
                return RegistrationValidationResult.Invalid(error.Message);
            }
            string[] actualParameters = method.GetParameters()
                .Select(parameter => parameter.ParameterType.FullName)
                .ToArray();
            if (method.DeclaringType?.FullName != descriptor.DeclaringTypeName
                || method.Name != descriptor.MethodName
                || method.ReturnType.FullName != descriptor.ReturnTypeName
                || !actualParameters.SequenceEqual(descriptor.ParameterTypeNames))
                return RegistrationValidationResult.Invalid(
                    $"Resolved U59 target '{targetId}' does not match its ingress descriptor.");
            if (!string.Equals(
                    descriptor.BindingFingerprint,
                    _catalog.Fingerprint(targetId),
                    StringComparison.Ordinal))
                return RegistrationValidationResult.Invalid(
                    $"Resolved U59 target '{targetId}' has a different binding fingerprint.");
            if (method.ReturnType == typeof(void))
            {
                if (descriptor.ReturnPolicy != ProposalReturnPolicy.Void)
                    return RegistrationValidationResult.Invalid(
                        $"Void U59 ingress '{targetId}' requires the void return policy.");
            }
            else if (descriptor.ReturnPolicy != ProposalReturnPolicy.ExplicitAdapter)
            {
                return RegistrationValidationResult.Invalid(
                    $"Non-void U59 ingress '{targetId}' requires an explicit return adapter.");
            }
            return RegistrationValidationResult.Valid;
        }
    }
}
