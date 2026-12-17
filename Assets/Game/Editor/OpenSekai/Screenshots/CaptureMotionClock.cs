using System;
using System.Collections.Generic;
using LitMotion;

namespace OpenSekai.EditorTools.Screenshots
{
    /// <summary>
    /// The screenshot driver's motion clock: a <see cref="ManualMotionDispatcher"/> for each kind of motion, all moved
    /// by the same steps. One dispatcher for every kind creates a kind's runner when its first motion is scheduled,
    /// with the runner's previous time at 0 and not at the dispatcher's time, so that motion's first update covered
    /// the whole run so far and it ended at once (the first add-score number of a live never showed). A kind's own
    /// dispatcher is at 0 when its runner is created, and a motion's progress depends only on the steps after it starts.
    /// </summary>
    internal sealed class CaptureMotionClock : IMotionScheduler
    {
        private readonly Dictionary<Type, ManualMotionDispatcher> _dispatchers = new Dictionary<Type, ManualMotionDispatcher>();
        // In the order the kinds first appeared, as one dispatcher updates its runners.
        private readonly List<ManualMotionDispatcher> _order = new List<ManualMotionDispatcher>();

        public IMotionScheduler Scheduler => this;

        public MotionHandle Schedule<TValue, TOptions, TAdapter>(ref MotionBuilder<TValue, TOptions, TAdapter> builder)
            where TValue : unmanaged
            where TOptions : unmanaged, IMotionOptions
            where TAdapter : unmanaged, IMotionAdapter<TValue, TOptions>
        {
            Type kind = typeof((TValue, TOptions, TAdapter));
            if (!_dispatchers.TryGetValue(kind, out ManualMotionDispatcher dispatcher))
            {
                dispatcher = new ManualMotionDispatcher();
                _dispatchers.Add(kind, dispatcher);
                _order.Add(dispatcher);
            }
            return dispatcher.Scheduler.Schedule(ref builder);
        }

        /// <summary>Moves every motion on by <paramref name="deltaTime"/> seconds.</summary>
        public void Update(double deltaTime)
        {
            for (int i = 0; i < _order.Count; i++) _order[i].Update(deltaTime);
        }

        /// <summary>Drops every motion and puts the clock back to 0. The dispatchers stay: each registered its storage.</summary>
        public void Reset()
        {
            for (int i = 0; i < _order.Count; i++) _order[i].Reset();
        }
    }
}
