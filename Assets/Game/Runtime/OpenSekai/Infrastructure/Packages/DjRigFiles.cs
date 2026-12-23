using System.Collections.Generic;
using System.IO;

namespace OpenSekai.Infrastructure.Packages
{
    // Only the verified 4.3 exports are supported. Never pass arbitrary binary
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
            if (files.Count == 34)
                for (int i = 0; i < 3; i++) Require($"dj-rig/buttons/{i}.png");
            if (files.Count is 31 or 34)
            {
                Require("dj-rig/fx/layers.bin", "ed6dbbaaec28f4eba50cfcc833be66d6054b0cbb4eb06549af0459b03fff55f8");
                for (int i = 0; i < 8; i++) Require($"dj-rig/fx/{i}.png");
            }
            if (files.Count is 22 or 31 or 34)
            {
                Require("dj-rig/result/combo.png");
                Require("dj-rig/result/flawless.png");
            }
            if (files.Count is 20 or 22 or 31 or 34)
            {
                Require("dj-rig/sera/body.skel", "caf3e158987f2050f41142be126cfc1fbe303a87a5b1482b2b9940b3b80dbd36");
                Require("dj-rig/sera/body.atlas", "797e471bd80450fe8f24a1767c3a86ec1a376971ce1f9ee50334380013b3134a");
                Require("dj-rig/sera/0.png");
                Require("dj-rig/rane/body.skel", "c06e1b012a59d9662155f1587f0d9741f9988952bf79bf821945e4850014858d");
                Require("dj-rig/rane/body.atlas", "efe202d5ecacd588389517c97cb3f4010b6078d234a26e2a4d7cf8d3cdc66ec4");
                Require("dj-rig/rane/0.png");
                Require("dj-rig/result/body.skel", "f87439d84dba2570800e1b5b7cbaeef7b37678e286fff847f81ed89d1f78e3e4");
                Require("dj-rig/result/body.atlas", "c3baf272fa68584328423cb587af9b93fca710c3a31a2a27c4ae33f391d84140");
                Require("dj-rig/result/0.png");
            }
            else if (files.Count != 11) throw new InvalidDataException("dj-rig");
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
