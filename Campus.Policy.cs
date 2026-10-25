using System;

namespace CcutRecovery {
    public sealed class Observation {
        public bool RadioOn = true;
        public bool Online;
        public bool CampusConnected;
        public bool CampusVisible;
        public bool CampusOnline;
        public bool PortalReady;
        public bool WifiConnecting;
        public bool AccessDenied;
        public bool VisibilityUnknown;
        public string Address;
    }
    public sealed class Decision {
        public string Action;
        public string State;
        public int Delay;
        public Decision(string action, string state, int delay) { Action = action; State = state; Delay = delay; }
    }
    public sealed class Policy {
        public bool Paused;
        public bool AccountBlocked;
        public bool ExplicitCampus;
        public DateTime ManualUntil;
        public DateTime OfflineSince;
        public DateTime SuccessSince;
        public DateTime NextAttempt;
        public DateTime LastPost;
        public int RetryLevel;
        public int CredentialErrors;
        public string State = "Starting";

        public void ManualChoice(bool campus, DateTime now) {
            ExplicitCampus = campus;
            ManualUntil = campus ? DateTime.MinValue : now.AddMinutes(5);
            OfflineSince = DateTime.MinValue;
            SuccessSince = DateTime.MinValue;
            NextAttempt = DateTime.MinValue;
        }
        public void AmbiguousDisconnect(DateTime now) {
            if (ManualUntil < now.AddSeconds(60)) ManualUntil = now.AddSeconds(60);
            ExplicitCampus = false;
        }
        public void RetryNow() {
            Paused = false; AccountBlocked = false; ExplicitCampus = true;
            ManualUntil = DateTime.MinValue; NextAttempt = DateTime.MinValue;
            RetryLevel = 0; CredentialErrors = 0;
        }
        public Decision Choose(Observation o, DateTime now) {
            if (Paused) return Result("Wait", "Paused", 0);
            if (!o.RadioOn) return Result("Wait", "WifiOff", 0);
            if (o.Online && !(ExplicitCampus && !AccountBlocked && (!o.CampusConnected || !o.CampusOnline))) {
                OfflineSince = DateTime.MinValue; NextAttempt = DateTime.MinValue;
                if (SuccessSince == DateTime.MinValue) { SuccessSince = now; return Result("Wait", "Stabilizing", 30); }
                if ((now - SuccessSince).TotalSeconds < 30) return Result("Wait", "Stabilizing", Math.Max(1, (int)Math.Ceiling(30 - (now - SuccessSince).TotalSeconds)));
                RetryLevel = 0; ExplicitCampus = false;
                return Result("Wait", "Online", 0);
            }
            SuccessSince = DateTime.MinValue;
            if (OfflineSince == DateTime.MinValue) OfflineSince = now;
            if (ManualUntil > now && !ExplicitCampus) return Result("Wait", "ManualGrace", Math.Max(1, (int)Math.Ceiling((ManualUntil - now).TotalSeconds)));
            if (o.AccessDenied) return Result("Wait", "WifiPermissionRequired", 0);
            if (o.WifiConnecting) return Result("Wait", "Connecting", 30);
            if (AccountBlocked) return Result("Wait", "AccountNeedsAttention", 0);
            if (NextAttempt > now) return Result("Wait", "RecoveryBackoff", Math.Max(1, (int)Math.Ceiling((NextAttempt - now).TotalSeconds)));
            if (!o.CampusConnected) {
                if (!o.CampusVisible && !o.VisibilityUnknown) { Backoff(now); return Result("Wait", "WaitingForCampus", SecondsToNext(now)); }
                return Result("Connect", "ConnectingCampus", 30);
            }
            if (o.CampusOnline) { Backoff(now); return Result("Wait", "InternetOrProxyFault", SecondsToNext(now)); }
            if (!o.PortalReady) { Backoff(now); return Result("Wait", "WaitingForPortal", SecondsToNext(now)); }
            if (LastPost != DateTime.MinValue && (now - LastPost).TotalSeconds < 60) return Result("Wait", "AuthenticationCooldown", (int)Math.Ceiling(60 - (now - LastPost).TotalSeconds));
            return Result("Authenticate", "Authenticating", 0);
        }
        public void Backoff(DateTime now) {
            int[] seconds = { 30, 60, 120, 300 };
            NextAttempt = now.AddSeconds(seconds[Math.Min(RetryLevel, seconds.Length - 1)]);
            RetryLevel = Math.Min(3, RetryLevel + 1);
        }
        public void Progress() { NextAttempt = DateTime.MinValue; }
        public void AuthResult(string result, DateTime now) {
            if (result == "Online") { CredentialErrors = 0; ExplicitCampus = false; Progress(); return; }
            if (result == "AccountError" || result == "MissingCredential") { AccountBlocked = true; State = "AccountNeedsAttention"; return; }
            // Transport/server/unknown failures are temporary; never exhaust a fixed attempt count.
            Backoff(now);
        }
        private int SecondsToNext(DateTime now) { return Math.Max(1, (int)Math.Ceiling((NextAttempt - now).TotalSeconds)); }
        private Decision Result(string action, string state, int delay) { State = state; return new Decision(action, state, delay); }
    }
}
