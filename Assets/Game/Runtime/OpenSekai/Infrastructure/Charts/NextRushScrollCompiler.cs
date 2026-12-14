using System;
using System.Collections.Generic;
using System.IO;
using OpenSekai.Charts;
using OpenSekai.Shared.Localization;

namespace OpenSekai.Infrastructure.Charts
{
    internal static class NextRushScrollCompiler
    {
        private const string GROUP = "#TIMESCALE_GROUP";
        private const string MARKER = "#TIMESCALE_CHANGE";

        /// <summary>
        /// Compiles every group's timeline. As upstream, a group whose chain is broken (bad reference, foreign
        /// owner, cycle, out-of-order or unsupported change) refuses the chart only when some entity uses it.
        /// Changes outside every chain and fields upstream does not import are ignored.
        /// </summary>
        internal static Dictionary<NextRushEntity, NextRushScrollTimeline> Compile(
            NextRushChart chart, Func<double, (double time, double bpm)> timingAt, bool constantScroll = false)
        {
            var groups = new Dictionary<NextRushEntity, NextRushScrollTimeline>();
            var broken = new Dictionary<NextRushEntity, InvalidDataException>();
            var visited = new HashSet<NextRushEntity>();
            foreach (var group in chart.Entities)
            {
                if (group.Archetype != GROUP) continue;
                try
                {
                    var timeline = CompileGroup(chart, group, visited, timingAt, constantScroll);
                    if (timeline != null) groups.Add(group, timeline);
                }
                catch (InvalidDataException e)
                {
                    broken.Add(group, e);
                }
            }

            if (broken.Count == 0) return groups;
            foreach (var entity in chart.Entities)
            {
                if (entity.Archetype is GROUP or MARKER) continue;
                string name = entity.Reference(GROUP);
                if (name != null && chart.NamedEntities.TryGetValue(name, out var used) && broken.TryGetValue(used, out var error))
                    throw error;
            }

            return groups;
        }

        private static NextRushScrollTimeline CompileGroup(NextRushChart chart, NextRushEntity group,
            HashSet<NextRushEntity> visited, Func<double, (double time, double bpm)> timingAt, bool constantScroll)
        {
            var changes = new List<NextRushScrollTimeline.Change>();
            var marker = Resolve(chart, group, "first", MARKER);
            while (marker != null)
            {
                if (!visited.Add(marker)) throw Invalid(L.T("变速事件链存在循环或共享节点"), marker);
                var owner = Resolve(chart, marker, GROUP, GROUP);
                if (owner != null && owner != group) throw Invalid(L.T("变速事件所属组不一致"), marker);
                // Match the runtime's bounded chart time while retaining double precision. A missing beat reads as 0.
                double beat = marker.Number("#BEAT");
                if (Math.Abs(beat) > 1000000)
                    throw Invalid(L.T("变速拍数超出范围"), marker);
                var (time, bpm) = timingAt(beat);
                double speed = marker.Number("#TIMESCALE");
                double skip = marker.Number("#TIMESCALE_SKIP") * 60 / bpm;
                double ease = marker.Number("#TIMESCALE_EASE");
                double style = marker.Number("transitionStyle");
                if (Math.Abs(time) > NextRushChart.MAX_ABSOLUTE_TIME_SECONDS || Math.Abs(speed) > 1e9 || Math.Abs(skip) > 1e9)
                    throw Invalid(L.T("变速时间、速度或跳距超出范围"), marker);
                if (ease < 0 || ease > 41 || ease % 1 != 0 || ease >= 30 && ease <= 37)
                    throw Invalid(L.T("变速缓动无效"), marker);
                if (style != 0 && style != 1) throw Invalid(L.T("变速模式无效"), marker);
                changes.Add(new NextRushScrollTimeline.Change(time, constantScroll ? 1d : speed, constantScroll ? 0d : skip,
                    constantScroll ? 0 : (int)ease, !constantScroll && style == 1,
                    marker.Number("hideNotes") != 0));
                marker = Resolve(chart, marker, "next", MARKER);
            }

            double forceSpeed = group.Number("forceNoteSpeed");
            return changes.Count > 0 || forceSpeed > 0
                ? new NextRushScrollTimeline(changes, constantScroll ? 0d : forceSpeed)
                : null;
        }

        private static NextRushEntity Resolve(NextRushChart chart, NextRushEntity source, string field, string archetype)
        {
            string name = source.Reference(field);
            if (name == null) return null;
            if (!chart.NamedEntities.TryGetValue(name, out var target) || target.Archetype != archetype)
                throw Invalid(L.T("变速引用无效 {0} → {1}", field, name), source);
            return target;
        }

        private static InvalidDataException Invalid(string message, NextRushEntity entity) =>
            // L10N: {0} says what is wrong with a speed change; {1} is the entity's name in the chart.
            new InvalidDataException(L.T("NextRUSH+ {0}：{1}", message, entity.Name ?? entity.Archetype));
    }
}
