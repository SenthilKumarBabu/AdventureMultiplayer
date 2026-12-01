using Cysharp.Threading.Tasks;
using DG.Tweening;
using PLAYERTWO.PlatformerProject;
using UnityEngine;

namespace AdventureMultiplayer
{
    [RequireComponent(typeof(Collider))]
    [AddComponentMenu("Adventure Multiplayer/Jumping Platform")]
    public class JumpingPlatform : MonoBehaviour
    {
        [SerializeField] private float bounceForce = 18f;
        [SerializeField] private float detectionRadius = 1.2f;
        [SerializeField] private float squishScale = 0.6f;
        [SerializeField] private float squishDuration = 0.1f;
        [SerializeField] private float cooldown = 0.5f;

        private Collider _myCollider;
        private bool _isOnCooldown;
        private Vector3 _originalScale;
        public float BounceForce => bounceForce;

        private void Awake()
        {
            _myCollider = GetComponent<Collider>();
            _originalScale = transform.localScale;
        }

        private void Update()
        {
            if (_isOnCooldown) return;

            var top = _myCollider.bounds.center + Vector3.up * (_myCollider.bounds.extents.y + 0.1f);
            // EntityController's player capsule is a trigger. Some characters have
            // no extra solid body collider, so ignoring triggers strands them on the cap.
            // The groundHit check below still requires contact with this exact platform.
            var hits = Physics.OverlapSphere(top, detectionRadius, ~0, QueryTriggerInteraction.Collide);

            foreach (var col in hits)
            {
                var player = col.GetComponentInParent<Player>();
                if (player == null) continue;
                if (!player.isAlive) continue;
                if (!player.isGrounded) continue;
                if (player.groundHit.collider != _myCollider) continue;
                // OverlapSphere includes the capsule radius, so a racer can be
                // detected while still on the low outer rim. Launch from the
                // top area itself; an early rim launch falls short of the bank.
                Vector3 fromCentre = player.position - top;
                fromCentre.y = 0f;
                if (fromCentre.sqrMagnitude > detectionRadius * detectionRadius) continue;
                float feetY = player.position.y - player.height * .5f;
                if (feetY < _myCollider.bounds.max.y - .35f) continue;

                player.verticalVelocity = Vector3.up * bounceForce;
                player.ResetJumps();
                player.states.Change<FallPlayerState>();
                player.GetComponent<RaceBotBrain>()?.OnBounceLaunch(_myCollider);
                LaunchAsync().Forget();
                break;
            }
        }

        private async UniTaskVoid LaunchAsync()
        {
            _isOnCooldown = true;

            await transform.DOScaleY(_originalScale.y * squishScale, squishDuration)
                           .SetEase(Ease.OutQuad)
                           .AsyncWaitForCompletion();

            transform.DOScaleY(_originalScale.y, squishDuration * 2f)
                     .SetEase(Ease.OutElastic);

            await UniTask.Delay((int)(cooldown * 1000));
            _isOnCooldown = false;
        }

        private void OnDestroy()
        {
            transform.DOKill();
        }
    }
}
