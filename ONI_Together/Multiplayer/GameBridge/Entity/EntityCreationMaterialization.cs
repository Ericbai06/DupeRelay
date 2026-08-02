using System;

namespace ONI_Together.Multiplayer.GameBridge.Entity
{
    public interface INativeMaterializationObservation
    {
        void MarkObservableSideEffect();
    }

    public sealed class NativeMaterializationTerminalException
        : InvalidOperationException
    {
        public EntityLifecycleIdentity Identity { get; }

        internal NativeMaterializationTerminalException(
            EntityLifecycleIdentity identity,
            Exception innerException)
            : base(
                "Native entity materialization failed after an observable side effect.",
                innerException)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        }
    }

    public sealed class EntityCreationMaterialization
    {
        private readonly LifecycleRegistry _lifecycles;

        public EntityCreationMaterialization(LifecycleRegistry lifecycles)
        {
            _lifecycles = lifecycles
                ?? throw new ArgumentNullException(nameof(lifecycles));
        }

        public ExpectedBindingDescriptor Execute(
            EntityLifecycleIdentity identity,
            ExpectedBindingDescriptor expectedBinding,
            Func<INativeMaterializationObservation, ExpectedBindingDescriptor>
                materializeNative)
        {
            if (identity == null)
                throw new ArgumentNullException(nameof(identity));
            if (expectedBinding == null || !expectedBinding.Matches(identity))
                throw new ArgumentException(
                    "Creation binding must exactly match the planned identity.",
                    nameof(expectedBinding));
            if (materializeNative == null)
                throw new ArgumentNullException(nameof(materializeNative));
            bool admitted = _lifecycles.AdmitCreation(identity);
            var observation = new NativeMaterializationObservation();
            bool nativeReturned = false;

            try
            {
                ExpectedBindingDescriptor observed = materializeNative(observation);
                nativeReturned = true;
                if (!observation.SideEffectObserved)
                    throw new InvalidOperationException(
                        "Native materializer returned without declaring its observable side effect.");
                observed = observed
                    ?? throw new InvalidOperationException(
                        "Native materialization returned no binding descriptor.");
                if (!expectedBinding.Equals(observed))
                    throw new InvalidOperationException(
                        "Native materialization returned a conflicting binding descriptor.");
                _lifecycles.Bind(identity, observed);
                return observed;
            }
            catch (Exception exception)
            {
                if (observation.SideEffectObserved || nativeReturned)
                {
                    _lifecycles.PoisonAfterNativeSideEffect(identity);
                    throw new NativeMaterializationTerminalException(
                        identity, exception);
                }
                if (admitted)
                    _lifecycles.RollbackUnboundAdmission(identity);
                throw;
            }
        }

        private sealed class NativeMaterializationObservation
            : INativeMaterializationObservation
        {
            internal bool SideEffectObserved { get; private set; }

            public void MarkObservableSideEffect()
            {
                if (SideEffectObserved)
                    throw new InvalidOperationException(
                        "Native materialization side effect was declared more than once.");
                SideEffectObserved = true;
            }
        }
    }
}
