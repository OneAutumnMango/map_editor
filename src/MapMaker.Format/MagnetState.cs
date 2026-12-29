using MapMaker.Format.Editing;

namespace MapMaker.Format
{
    /// <summary>Which magnet surface the car is stuck to. Fed once per physics tick.</summary>
    public class MagnetState
    {
        /// <summary>Seconds after a jump during which contact is ignored.</summary>
        public const float JumpBlock = 0.25f;

        float _blocked;
        float _lost;
        float _release;

        public bool Active { get; private set; }
        public Vec3 Normal { get; private set; }
        public float Strength { get; private set; }

        /// <param name="contactNormal">Null when touching nothing.</param>
        /// <param name="contact">Null when touching a surface that is not a preset.</param>
        public void Step(Vec3? contactNormal, SurfacePreset contact, float dt)
        {
            if (_blocked > 0)
            {
                _blocked -= dt;
                return;
            }

            if (contactNormal == null)
            {
                _lost += dt;
                if (_lost >= _release)
                    Release();
            }
            else if (contact != null && contact.Magnet > 0)
            {
                Active = true;
                Normal = contactNormal.Value;
                Strength = contact.Magnet;
                _release = contact.MagnetRelease;
                _lost = 0;
            }
            else
            {
                Release();
            }
        }

        public void Jumped()
        {
            Release();
            _blocked = JumpBlock;
        }

        public void Reset()
        {
            Release();
            _blocked = 0;
        }

        void Release()
        {
            Active = false;
            Normal = default;
            Strength = 0;
            _lost = 0;
            _release = 0;
        }
    }
}
