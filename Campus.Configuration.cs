using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace CcutRecovery {
    public sealed class CampusNetwork {
        public string AddressPrefix;
        public string Gateway;
    }
    public sealed class Configuration {
        public string AdapterId;
        // Profile remains readable for installations created before the campus list existed.
        public string Profile = "CCUT-STU5G";
        public string[] Profiles;
        public CampusNetwork[] Networks;
        public string Portal = "http://222.28.211.100/";

        public string[] CampusProfiles() {
            List<string> profiles = new List<string>();
            string[] input = Profiles != null && Profiles.Length > 0 ? Profiles : new string[] { Profile };
            foreach (string name in input) {
                if (!String.IsNullOrWhiteSpace(name) && !profiles.Contains(name.Trim())) profiles.Add(name.Trim());
            }
            if (profiles.Count == 0) profiles.Add("CCUT-STU5G");
            return profiles.ToArray();
        }
        public bool IsCampusProfile(string name) {
            foreach (string allowed in CampusProfiles()) if (String.Equals(allowed, name, StringComparison.Ordinal)) return true;
            return false;
        }
        public string SelectProfile(string connected, string[] visible, int attempt) {
            // Keep any connected campus profile, even if a different one has a stronger signal.
            if (IsCampusProfile(connected)) return connected;
            if (visible != null) {
                foreach (string candidate in visible) if (IsCampusProfile(candidate)) return candidate;
            }
            // Scanning may be restricted by Windows location permissions. Alternate only
            // while disconnected, so one unavailable saved campus profile cannot starve another.
            string[] profiles = CampusProfiles();
            return profiles[(int)((uint)attempt % (uint)profiles.Length)];
        }
        public bool IsCampusAddress(string address, string gateway) {
            IPAddress ip;
            if (!IPAddress.TryParse(address, out ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            CampusNetwork[] networks = Networks;
            if (networks == null || networks.Length == 0) networks = new CampusNetwork[] {
                new CampusNetwork { AddressPrefix="10.243.", Gateway="10.243.255.254" },
                new CampusNetwork { AddressPrefix="10.73.", Gateway="10.73.127.254" }
            };
            foreach (CampusNetwork network in networks) {
                if (network != null && !String.IsNullOrEmpty(network.AddressPrefix) && ip.ToString().StartsWith(network.AddressPrefix, StringComparison.Ordinal) && gateway == network.Gateway) return true;
            }
            return false;
        }
    }
}
