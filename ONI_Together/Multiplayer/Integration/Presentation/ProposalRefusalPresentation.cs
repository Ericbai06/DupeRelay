using System;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>One bounded notice per new refusal; observing again never extends it.</summary>
    internal sealed class ProposalRefusalPresentation
    {
        private readonly Func<double> _clock;
        private long _seen;
        private double _expires;
        private string _reason;

        internal ProposalRefusalPresentation(Func<double> clock, long seen = 0)
        {
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _seen = seen;
        }

        internal void Observe(long ordinal, string reason)
        {
            if (ordinal <= _seen) return;
            _seen = ordinal;
            _expires = _clock() + 5;
            _reason = string.IsNullOrWhiteSpace(reason) ? null
                : reason.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (_reason != null && _reason.Length > 180) _reason = _reason.Substring(0, 180) + "…";
        }

        internal string Read()
        {
            if (_clock() >= _expires) return null;
            return MultiplayerText.Format("Action declined. Other actions remain available.\n{0}",
                "本次操作未接受，可继续其他操作。\n{0}", _reason
                    ?? MultiplayerText.Format("The action cannot be applied in the current state.", "当前状态无法执行该操作。"));
        }
    }
}
