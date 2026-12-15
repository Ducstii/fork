using System;
using UnityEngine;

namespace Mirror
{
    [DisallowMultipleComponent]
    [AddComponentMenu("Network/ Interest Management/ Match/Network Match")]
    [HelpURL("https://mirror-networking.gitbook.io/docs/guides/interest-management")]
    public class NetworkMatch : NetworkBehaviour
    {
        Guid _matchId;

#pragma warning disable IDE0052
        [SerializeField, ReadOnly]
        [Tooltip("Match ID is shown here on server for debugging purposes.")]
        string MatchID = string.Empty;
#pragma warning restore IDE0052

        public Guid matchId
        {
            get => _matchId;
            set
            {
                if (!NetworkServer.active)
                    throw new InvalidOperationException("matchId can only be set at runtime on active server");

                if (_matchId == value)
                    return;

                Guid oldMatch = _matchId;
                _matchId = value;
                MatchID = value.ToString();

                if (isServer && NetworkServer.aoi is MatchInterestManagement matchInterestManagement)
                    matchInterestManagement.OnMatchChanged(this, oldMatch);
            }
        }
    }
}
