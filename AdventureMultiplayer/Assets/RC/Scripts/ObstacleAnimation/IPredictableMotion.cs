using UnityEngine;

namespace ithappy.rc
{
    /// <summary>
    /// An animator whose motion is a closed-form function of time, so its future pose can be
    /// computed exactly. Bots use this to ask "will this hammer be in my way when I get there?"
    /// instead of only "is it in my way right now?" (see AdventureMultiplayer.BotMotionPredictor).
    /// </summary>
    public interface IPredictableMotion
    {
        /// <summary>World-space pose of this transform <paramref name="secondsAhead"/> from now.</summary>
        void PredictPose(float secondsAhead, out Vector3 position, out Quaternion rotation);
    }
}
