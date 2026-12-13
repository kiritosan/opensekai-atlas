namespace OpenSekai.App.UI
{
    // Two seconds to warm up, then three consecutive slow two-second windows.
    internal sealed class CompanionPerformance
    {
        private double _elapsed;
        private int _frames, _slow;
        private bool _warm;
        internal double Fps { get; private set; }
        internal bool Reduced { get; private set; }

        internal bool Observe(double seconds, int target)
        {
            if (seconds <= 0 || seconds > .5)
            {
                _elapsed = 0;
                _frames = _slow = 0;
                return false;
            }
            _elapsed += seconds;
            _frames++;
            if (_elapsed < 2) return false;
            if (_warm)
            {
                Fps = _frames / _elapsed;
                double floor = target > 0 ? System.Math.Min(45, target * .75) : 23;
                _slow = Fps < floor ? _slow + 1 : 0;
                Reduced |= _slow >= 3;
            }
            _warm = true;
            _elapsed = 0;
            _frames = 0;
            return Fps > 0;
        }
    }
}
