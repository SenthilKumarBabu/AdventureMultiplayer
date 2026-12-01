using PLAYERTWO.PlatformerProject;

namespace AdventureMultiplayer
{
    /// <summary>
    /// Drop this onto any platform that uses an external script for movement/rotation
    /// (e.g. OscillateRotation, OscillatePosition). It registers the object as a Platform
    /// so the Entity attachment system attaches standing players, then propagates the
    /// platform's position/rotation delta to them each frame via LateUpdate.
    ///
    /// Order: external script moves platform in Update → LateUpdate picks up the delta.
    /// </summary>
    [UnityEngine.AddComponentMenu("Adventure Multiplayer/Dynamic Platform")]
    public class DynamicPlatform : Platform
    {
        [UnityEngine.SerializeField] private bool rotateRiders;
        protected override void Awake()
        {
            base.Awake();
            CacheTransform();
        }

        public override void PlatformUpdate()
        {
            // Intentionally empty: movement is driven by the external script.
            // LateUpdate handles caching and propagation.
        }

        /// <summary>
        /// Overrides the base to move attached transforms with the platform
        /// Orientation is preserved by default for spinning discs. Rocking decks
        /// opt into rotation so the rider's capsule stays aligned with the surface.
        /// </summary>
        protected override void HandleAttachedTransforms()
        {
            for (int i = m_attachedTransforms.Count - 1; i >= 0; i--)
            {
                var attach = m_attachedTransforms[i];
                // Despawning a rider can destroy its Transform before it detaches.
                if (attach == null)
                {
                    m_attachedTransforms.RemoveAt(i);
                    continue;
                }
                var attachOffset   = attach.position - transform.position;
                var positionOffset = transform.position - m_lastPosition;
                var rotationOffset = transform.rotation * UnityEngine.Quaternion.Inverse(m_lastRotation);
                var finalOffset    = attachOffset + positionOffset;
                attach.position    = transform.position + rotationOffset * finalOffset;
                if (rotateRiders) attach.rotation = rotationOffset * attach.rotation;
            }
        }

        private void LateUpdate()
        {
            SyncRiders();
        }

        // Rocking decks call this before character sweeps; LateUpdate applies
        // only any remaining movement for other external animation drivers.
        public void SyncRiders()
        {
            HandleAttachedTransforms();
            CacheTransform();
        }
    }
}
