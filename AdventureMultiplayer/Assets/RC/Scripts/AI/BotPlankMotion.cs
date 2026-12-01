using UnityEngine;

namespace AdventureMultiplayer
{
    // Drive this deck and its riders before character collision sweeps. Keep the
    // original prefab's one-sided cubic swing and random startup delay.
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-100)]
    public sealed class BotPlankMotion : MonoBehaviour, ithappy.rc.IPredictableMotion
    {
        [SerializeField] private ithappy.OscillateRotation source;
        private Quaternion m_reference;
        private float m_startedAt, m_delay;
        private bool m_initialized;
        private DynamicPlatform m_platform;
        public bool Ready => m_initialized && source != null;

        private void Awake() => Initialize();
        private void Initialize()
        {
            if (source == null) source = GetComponent<ithappy.OscillateRotation>();
            m_reference = transform.rotation;
            m_platform = GetComponent<DynamicPlatform>();
            m_startedAt = Time.time;
            m_delay = source != null && source.useRandomDelay ? Random.Range(0f, source.maxRandomDelay) : 0f;
            if (source != null) source.enabled = false;
            m_initialized = true;
        }
        public void PredictPose(float secondsAhead, out Vector3 position, out Quaternion rotation)
        {
            position = transform.position;
            rotation = transform.rotation;
            if (!Ready) return;
            float elapsed = Mathf.Max(0f, Time.time + Mathf.Max(0f, secondsAhead) - m_startedAt - m_delay);
            float phase = Mathf.Repeat(elapsed / Mathf.Max(.01f, source.duration * .5f), 2f);
            float t = phase <= 1f ? phase : 2f - phase;
            float eased = t < .5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) * .5f;
            rotation = m_reference * Quaternion.AngleAxis(source.rotationAngle * eased, source.rotationAxis);
        }
        private void Update()
        {
            PredictPose(0f, out _, out var rotation);
            transform.rotation = rotation;
            if (m_platform != null) m_platform.SyncRiders();
            Physics.SyncTransforms();
        }
    }
}
