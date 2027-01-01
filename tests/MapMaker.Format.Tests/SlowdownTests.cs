using System;
using System.Collections.Generic;
using MapMaker.Format;
using MapMaker.Format.Records;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class SlowdownTests
    {
        private const float Max = 45f, Tick = 0.02f;

        // Full throttle: the engine adds speed every tick, up to the top speed.
        private static float After(float speed, float amount, float seconds, float engine = 0.5f)
        {
            float last = speed;
            for (int i = 0; i < (int)Math.Round(seconds / Tick); i++)
                last = speed = Slowdown.Apply(last, Math.Min(speed + engine, Max), Max, amount, Tick);
            return speed;
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(5f)]
        [InlineData(11f)]
        public void Slow_cars_are_untouched(float speed)
        {
            Assert.Equal(speed, Slowdown.Apply(speed, speed, Max, 1f, Tick));
        }

        [Fact]
        public void Off_does_nothing()
        {
            Assert.Equal(Max, Slowdown.Apply(Max, Max, Max, 0f, Tick));
        }

        [Fact]
        public void Speed_drops_linearly_with_time_whatever_the_throttle()
        {
            float first = Max - After(Max, 0.5f, 0.5f);
            Assert.InRange(first, 4f, 5f); // 20% of the top speed per second
            Assert.InRange(Max - After(Max, 0.5f, 1f), 2 * first - 0.1f, 2 * first + 0.1f);
            Assert.InRange(Max - After(Max, 0.5f, 0.5f, engine: 0f), first - 0.1f, first + 0.1f);
        }

        [Fact]
        public void It_never_goes_below_a_quarter_of_the_top_speed()
        {
            Assert.InRange(After(Max, 1f, 20f), Max / 4 - 0.01f, Max / 4 + 0.01f);
        }

        [Fact]
        public void A_stopped_car_can_drive_up_to_the_floor()
        {
            Assert.InRange(After(0f, 1f, 20f), Max / 4 - 0.01f, Max / 4 + 0.01f);
        }

        [Fact]
        public void The_players_own_braking_is_kept()
        {
            Assert.Equal(30f, Slowdown.Apply(Max, 30f, Max, 0.5f, Tick));
        }

        private static MapDocument Doc(float amount) => new MapDocument
        {
            Pieces = new List<PieceRef> { new PieceRef { Piece = "obstacle/a", Surface = "Rough" } },
            Surfaces = new List<SurfacePreset> { new SurfacePreset { Name = "Rough", Base = "Asphalt", Tint = "#40E070", Slowdown = amount } },
        };

        [Fact]
        public void Saves_clamped_and_changes_the_hash()
        {
            Assert.Equal(0.5f, MapSerializer.Load(MapSerializer.Save(Doc(0.5f))).Surfaces[0].Slowdown);
            Assert.Equal(3f, MapSerializer.Load(MapSerializer.Save(Doc(7f))).Surfaces[0].Slowdown);
            Assert.NotEqual(LayoutHash.Of(Doc(0f)), LayoutHash.Of(Doc(0.5f)));
            Assert.DoesNotContain("slowdown", MapSerializer.Save(Doc(0f)).ToLowerInvariant());
        }
    }
}
