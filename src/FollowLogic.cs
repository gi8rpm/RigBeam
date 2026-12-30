using System;

namespace RigBeam
{
    public enum FollowState { Off, NoRadio, AntennaOffline, RadioOffline, OutOfRange, Holding, Settling, OnFrequency, Refused, Send }

    public sealed class FollowInput
    {
        public bool Follow, AntennaOnline, RadioOnline, Transmitting;
        public string RadioId;
        public double FreqHz;
        public int AntennaKHz, MinMHz, MaxMHz, StepKHz, SettleMs;
        public long NowMs;
    }

    /// <summary>
    /// Decides when the antenna should be told to move. No I/O, so it can be tested by itself.
    ///  - Nothing is sent while a radio transmits, or for one second after.
    ///  - While tuning, the dial has to rest for SettleMs and be StepKHz away from the last tuned frequency.
    ///  - After switching radios or reconnecting, it moves at once, but only if the antenna is not already there.
    ///  - Movement is compared with the last frequency sent, so changes made on the RCU-06 panel are left alone
    ///    until the radio is tuned again.
    /// </summary>
    public sealed class FollowLogic
    {
        public const int TxHangMs = 1000;

        string radioId;
        int referenceKHz, refusedKHz, candidateKHz;
        long candidateSince, lastTx = long.MinValue / 2;
        bool resync = true, force;

        public int TargetKHz { get; private set; }

        /// <summary>Send the next valid frequency even if the antenna appears to be on it already.</summary>
        public void Force() { force = true; refusedKHz = 0; }

        public FollowState Step(FollowInput i)
        {
            if (i.Transmitting) lastTx = i.NowMs;
            if (i.RadioId != radioId)
            {
                radioId = i.RadioId;
                resync = true;
                refusedKHz = 0;
                candidateKHz = 0;
            }
            if (!i.AntennaOnline) { resync = true; return FollowState.AntennaOffline; }
            if (!i.Follow) return FollowState.Off;
            if (string.IsNullOrEmpty(i.RadioId)) return FollowState.NoRadio;
            if (!i.RadioOnline || i.FreqHz <= 0) return FollowState.RadioOffline;

            int kHz = (int)Math.Round(Math.Min(i.FreqHz / 1000.0, 1e9));
            TargetKHz = kHz;
            if (kHz != candidateKHz) { candidateKHz = kHz; candidateSince = i.NowMs; }

            // The range arrives as whole MHz, so allow the rest of the top one and let the controller decide.
            if (kHz > 65535 || kHz < i.MinMHz * 1000 || (i.MaxMHz > 0 && kHz > i.MaxMHz * 1000 + 999)) return FollowState.OutOfRange;

            if (resync && !force && i.AntennaKHz > 0 && Math.Abs(kHz - i.AntennaKHz) < i.StepKHz)
            {
                referenceKHz = i.AntennaKHz;
                resync = false;
            }
            if (!force && !resync && Math.Abs(kHz - referenceKHz) < i.StepKHz) return FollowState.OnFrequency;
            if (refusedKHz != 0 && Math.Abs(kHz - refusedKHz) < i.StepKHz) return FollowState.Refused;
            if (i.NowMs - lastTx < TxHangMs) return FollowState.Holding;
            if (!force && !resync && i.NowMs - candidateSince < i.SettleMs) return FollowState.Settling;
            return FollowState.Send;
        }

        public void Sent(int kHz) { referenceKHz = kHz; refusedKHz = 0; resync = false; force = false; }
        public void WasRefused(int kHz) { refusedKHz = kHz; force = false; }
    }
}
