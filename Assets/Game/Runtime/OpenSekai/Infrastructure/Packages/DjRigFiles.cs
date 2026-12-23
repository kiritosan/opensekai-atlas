using System.Collections.Generic;
using System.IO;

namespace OpenSekai.Infrastructure.Packages
{
    // Only the two verified 4.3 exports are supported. Never pass arbitrary binary
    // counts, atlas paths or version strings from an imported ZIP to the runtime.
    internal static class DjRigFiles
    {
        internal static void Validate(Dictionary<string, string> files)
        {
            void Require(string key, string expected = null)
            {
                if (!files.TryGetValue(key, out string hash) || expected != null && hash != expected)
                    throw new InvalidDataException(key);
            }
            if (files.Count != 11) throw new InvalidDataException("dj-rig");
            Require("dj-rig/left/body.skel", "0b19eba52865ba065a6d7279aadf22df7e1e9428d49cfcf042ccbb6c5d0f4bec");
            Require("dj-rig/right/body.skel", "e38ac7648ff522f609cf8c13a7b9b227be5592301f8048c4d3379257bdcc7098");
            Require("dj-rig/left/body.atlas", "abe26833fb46d4cb6df2ed125a70d35499882e9c553f21280c79cf2383581860");
            Require("dj-rig/right/body.atlas", "9368e22b2385efefc9d4e30dce8b96a137b6c91b5033bd2da597fc0c25995321");
            foreach (string root in new[] { "dj-rig/left/", "dj-rig/right/" })
            {
                Require(root + "deck.png");
                Require(root + "0.png");
                Require(root + "1.png");
            }
            Require("dj-rig/right/2.png");
        }
    }
}
