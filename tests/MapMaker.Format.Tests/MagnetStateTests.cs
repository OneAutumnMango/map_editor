using MapMaker.Format.Editing;
using Xunit;

namespace MapMaker.Format.Tests
{
    public class MagnetStateTests
    {
        static readonly Vec3 Wall = new Vec3(1, 0, 0);

        static SurfacePreset Magnet(float release = 0.25f) =>
            new SurfacePreset { Magnet = 2f, MagnetRelease = release };

        static MagnetState Attached(float release = 0.25f)
        {
            var state = new MagnetState();
            state.Step(Wall, Magnet(release), 0.02f);
            return state;
        }

        static void AssertReleased(MagnetState state)
        {
            Assert.False(state.Active);
            Assert.Equal(default, state.Normal);
            Assert.Equal(0f, state.Strength);
        }

        [Fact]
        public void Touching_a_magnet_activates_with_its_normal_and_strength()
        {
            var state = Attached();

            Assert.True(state.Active);
            Assert.Equal(Wall, state.Normal);
            Assert.Equal(2f, state.Strength);
        }

        [Fact]
        public void Touching_a_non_magnet_releases_at_once()
        {
            var state = Attached();
            state.Step(Wall, null, 0.02f);
            AssertReleased(state);

            state = Attached();
            state.Step(Wall, new SurfacePreset(), 0.02f);
            AssertReleased(state);
        }

        [Fact]
        public void Contact_lost_holds_for_the_release_time_then_lets_go()
        {
            var state = Attached();

            state.Step(null, null, 0.1f);
            state.Step(null, null, 0.1f);
            Assert.True(state.Active);
            Assert.Equal(Wall, state.Normal);
            Assert.Equal(2f, state.Strength);

            state.Step(null, null, 0.1f);
            AssertReleased(state);
        }

        [Fact]
        public void Regained_contact_restarts_the_release_time()
        {
            var state = Attached();

            state.Step(null, null, 0.2f);
            state.Step(Wall, Magnet(), 0.02f);
            state.Step(null, null, 0.2f);

            Assert.True(state.Active);
        }

        [Fact]
        public void Zero_release_lets_go_on_the_first_step_without_contact()
        {
            var state = Attached(release: 0f);

            state.Step(null, null, 0.02f);

            AssertReleased(state);
        }

        [Fact]
        public void Jump_releases_and_ignores_contact_for_0_25_s()
        {
            var state = Attached();

            state.Jumped();
            AssertReleased(state);

            for (var i = 0; i < 12; i++) // 0.24 s of physics ticks
            {
                state.Step(Wall, Magnet(), 0.02f);
                AssertReleased(state);
            }

            state.Step(Wall, Magnet(), 0.02f);
            state.Step(Wall, Magnet(), 0.02f);
            Assert.True(state.Active);
        }

        [Fact]
        public void Reset_clears_everything_including_the_jump_block()
        {
            var state = Attached();
            state.Reset();
            AssertReleased(state);

            state.Jumped();
            state.Reset();
            state.Step(Wall, Magnet(), 0.02f);
            Assert.True(state.Active);
        }
    }
}
