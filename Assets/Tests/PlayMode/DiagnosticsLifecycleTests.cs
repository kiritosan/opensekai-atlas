using NUnit.Framework;
using OpenSekai.Diagnostics;
using OpenSekai.Shared.Diagnostics;
using UnityEngine;

namespace OpenSekai.Tests.PlayMode
{
    public sealed class DiagnosticsLifecycleTests
    {
        [Test]
        public void HiddenHudKeepsItsLifecycleAndFollowsBothSwitches()
        {
            var hud = Object.FindFirstObjectByType<PerformanceHud>(FindObjectsInactive.Include);
            Assert.That(hud, Is.Not.Null);
            bool trace = LiveTrace.Enabled;
            bool preference = PerformanceHud.Enabled;
            bool panel = PerformanceHud.PanelEnabled;
            try
            {
                LiveTrace.Enabled = false;
                PerformanceHud.PanelEnabled = true;
                Assert.That(hud.isActiveAndEnabled, Is.True);
                PerformanceHud.PanelEnabled = false;
                PerformanceHud.Enabled = true;
                Assert.That(hud.gameObject.activeInHierarchy, Is.True, "even a never-shown HUD must receive OnDestroy");
                Assert.That(hud.isActiveAndEnabled, Is.False);
                LiveTrace.Enabled = true;
                Assert.That(hud.isActiveAndEnabled, Is.True);
                PerformanceHud.Enabled = false;
                Assert.That(hud.isActiveAndEnabled, Is.False);
            }
            finally
            {
                PerformanceHud.PanelEnabled = panel;
                PerformanceHud.Enabled = preference;
                LiveTrace.Enabled = trace;
            }
        }

        [Test]
        public void LongFrameLogFollowsOwnSwitchIndependentOfTestMode()
        {
            bool trace = LiveTrace.Enabled;
            bool hudPref = PerformanceHud.Enabled;
            bool frameLogPref = LongFrameLog.Enabled;
            try
            {
                LiveTrace.Enabled = false;
                PerformanceHud.Enabled = false;
                LongFrameLog.Enabled = true;
                Assert.That(LongFrameLog.IsInstalled, Is.True, "frame timing log should run even when test mode and HUD are off");

                LongFrameLog.Enabled = false;
                Assert.That(LongFrameLog.IsInstalled, Is.False, "turning off frame timing log should remove it");

                LiveTrace.Enabled = true;
                PerformanceHud.Enabled = true;
                Assert.That(LongFrameLog.IsInstalled, Is.False, "test mode and HUD should not re-enable frame timing log once turned off");
            }
            finally
            {
                LongFrameLog.Enabled = frameLogPref;
                PerformanceHud.Enabled = hudPref;
                LiveTrace.Enabled = trace;
            }
        }
    }
}
