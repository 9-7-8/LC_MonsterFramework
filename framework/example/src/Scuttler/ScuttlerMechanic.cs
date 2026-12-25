using GameNetcodeStuff;
using MonsterFramework;

namespace Scuttler
{
    /// <summary>The scuttler's own mechanic: once it's down to its last hit it panics, and runs half as fast again.</summary>
    public class ScuttlerMechanic : MonsterMechanic
    {
        /// <inheritdoc/>
        public override void OnHurt(int damage, PlayerControllerB by)
        {
            if (Api.HealthOf(Monster) == 1) Monster.SpeedBoost = 1.5f;
        }
    }
}
