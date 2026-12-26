using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace GOS2Improve.Modules
{
    /// <summary>
    /// Fixes all 3 root causes of unreliable Shift Burst ("Skill") in PlayerController.Update:
    ///   1. Stock used Input.GetButtonUp("Skill") (delayed release trigger) -> switches to instant
    ///      key-down detection (GetButtonDown("Skill") / LeftShift / RightShift) + 150ms input buffer.
    ///   2. Stock decremented SkillCnt BEFORE checking DodgeFlg / Dodgekey / DamageTrigger, so any
    ///      conflicting branch jumped past Skill execution (0x143d) and wasted a charge with zero effect!
    ///      Now checks full eligibility before consuming, forces Dodgekey=0 on burst frame, and guards
    ///      in Postfix so a consumed charge ALWAYS triggers the burst (or refunds if dead/won).
    ///   3. Resets competing Animator triggers on burst activation + 1.35s anti-softlock watchdog if
    ///      an animation event is interrupted, ensuring SkillFlg never gets permanently stuck.
    /// </summary>
    internal static class ShiftBurstFixModule
    {
        private static readonly FastField<PlayerController, int> PC_SkillCnt = new FastField<PlayerController, int>("SkillCnt");
        private static readonly FastField<PlayerController, int> PC_SkillFlg = new FastField<PlayerController, int>("SkillFlg");
        private static readonly FastField<PlayerController, int> PC_SpSkillFlg = new FastField<PlayerController, int>("SpSkillFlg");
        private static readonly FastField<PlayerController, int> PC_DodgeFlg = new FastField<PlayerController, int>("DodgeFlg");
        private static readonly FastField<PlayerController, int> PC_Dodgekey = new FastField<PlayerController, int>("Dodgekey");
        private static readonly FastField<PlayerController, int> PC_StopFlg = new FastField<PlayerController, int>("StopFlg");
        private static readonly FastField<PlayerController, int> PC_PlayerWin = new FastField<PlayerController, int>("PlayerWin");
        private static readonly FastField<PlayerController, int> PC_PlayerDefeat = new FastField<PlayerController, int>("PlayerDefeat");
        private static readonly FastField<PlayerController, string> PC_Animestatus = new FastField<PlayerController, string>("animestatus");
        private static readonly FastField<PlayerController, Animator> PC_Animator = new FastField<PlayerController, Animator>("animator");
        private static readonly FastField<PlayerController, Rigidbody2D> PC_Rigid2D = new FastField<PlayerController, Rigidbody2D>("rigid2D");
        private static readonly FastField<PlayerController, PlayerStatus> PC_PlayerStatus = new FastField<PlayerController, PlayerStatus>("PlayerStatusScript");

        private static readonly MethodInfo MiGetButtonUp = AccessTools.Method(typeof(Input), "GetButtonUp", new[] { typeof(string) });
        private static readonly MethodInfo MiInterceptGetButtonUp = AccessTools.Method(typeof(ShiftBurstFixModule), "InterceptGetButtonUp");

        private static readonly string[] CompetingTriggers = new[]
        {
            "WalkTrigger", "WaitTrigger",
            "DodgeUpTrigger", "DodgeDownTrigger", "DodgeLeftTrigger", "DodgeRightTrigger",
            "DodgeUpLeftTrigger", "DodgeUpRightTrigger", "DodgeDownLeftTrigger", "DodgeDownRightTrigger"
        };

        private static float _bufferedUntil;
        private static float _skillActiveSince = -1f;
        private static PlayerController _currentUpdatingPlayer;

        public static void Initialize(Harmony harmony)
        {
            MethodInfo update = AccessTools.Method(typeof(PlayerController), "Update");
            if (update != null)
            {
                harmony.Patch(
                    update,
                    prefix: new HarmonyMethod(typeof(ShiftBurstFixModule), "PlayerUpdatePrefix"),
                    postfix: new HarmonyMethod(typeof(ShiftBurstFixModule), "PlayerUpdatePostfix"),
                    transpiler: new HarmonyMethod(typeof(ShiftBurstFixModule), "PlayerUpdateTranspiler"));
            }

            UnityEngine.SceneManagement.SceneManager.sceneUnloaded += delegate
            {
                _bufferedUntil = 0f;
                _skillActiveSince = -1f;
                _currentUpdatingPlayer = null;
            };

            GOS2ImprovePlugin.Log.LogInfo("[ShiftBurstFix] Active (instant Shift press + 150ms buffer + zero-waste guard + anti-softlock).");
        }

        private static IEnumerable<CodeInstruction> PlayerUpdateTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            int patched = 0;
            foreach (CodeInstruction ci in instructions)
            {
                if (ci.Calls(MiGetButtonUp))
                {
                    patched++;
                    yield return new CodeInstruction(OpCodes.Call, MiInterceptGetButtonUp) { labels = ci.labels, blocks = ci.blocks };
                }
                else
                {
                    yield return ci;
                }
            }
            GOS2ImprovePlugin.Log.LogInfo(string.Format("[ShiftBurstFix] PlayerController.Update GetButtonUp hooks={0}", patched));
        }

        public static bool InterceptGetButtonUp(string buttonName)
        {
            if (buttonName != "Skill")
            {
                return Input.GetButtonUp(buttonName);
            }

            PlayerController pc = _currentUpdatingPlayer;
            if (pc == null) return Input.GetButtonDown(buttonName);

            bool pressedNow = Input.GetButtonDown("Skill")
                || Input.GetKeyDown(KeyCode.LeftShift)
                || Input.GetKeyDown(KeyCode.RightShift);

            float now = Time.unscaledTime;
            if (pressedNow)
            {
                _bufferedUntil = now + 0.15f; // 150ms input buffer
            }

            if (now > _bufferedUntil)
            {
                return false;
            }

            if (!CanExecuteBurstNow(pc))
            {
                return false; // Keep buffered until eligible; NEVER consume SkillCnt while blocked!
            }

            // Eligible! Consume buffer and prevent Dodgekey from stealing priority this frame
            _bufferedUntil = 0f;
            PC_Dodgekey.Set(pc, 0);
            return true;
        }

        private static bool CanExecuteBurstNow(PlayerController pc)
        {
            if (PC_SkillCnt.Get(pc) < 1) return false;
            if (PC_SpSkillFlg.Get(pc) != 0) return false;
            if (PC_SkillFlg.Get(pc) != 0) return false;
            if (PC_DodgeFlg.Get(pc) != 0) return false;
            if (PC_StopFlg.Get(pc) != 0) return false;
            if (PC_PlayerWin.Get(pc) != 0) return false;
            if (PC_PlayerDefeat.Get(pc) != 0) return false;

            string st = PC_Animestatus.Get(pc);
            if (st == "DamageTrigger" || st == "GameOver" || st == "KnockDownTrigger")
            {
                return false;
            }
            return true;
        }

        private static void PlayerUpdatePrefix(PlayerController __instance, out int __state)
        {
            _currentUpdatingPlayer = __instance;
            int preCnt = PC_SkillCnt.Get(__instance);
            int preFlg = PC_SkillFlg.Get(__instance);

            // Capture key press even if Update exits early (e.g. while paused/cutscene/knockback)
            if (Input.GetButtonDown("Skill") || Input.GetKeyDown(KeyCode.LeftShift) || Input.GetKeyDown(KeyCode.RightShift))
            {
                _bufferedUntil = Time.unscaledTime + 0.15f;
            }

            // Anti-softlock watchdog: if SkillFlg has been stuck active for >1.35s, clear it
            if (preFlg != 0)
            {
                if (_skillActiveSince < 0f)
                {
                    _skillActiveSince = Time.time;
                }
                else if ((Time.time - _skillActiveSince) > 1.35f)
                {
                    PC_SkillFlg.Set(__instance, 0);
                    PlayerStatus ps = PC_PlayerStatus.Get(__instance);
                    if (ps != null) ps.SetSkillFlg(0);
                    _skillActiveSince = -1f;
                    preFlg = 0;
                    GOS2ImprovePlugin.Log.LogWarning("[ShiftBurstFix] Watchdog cleared stuck SkillFlg (>1.35s).");
                }
            }
            else
            {
                _skillActiveSince = -1f;
            }

            // Pack (preCnt << 1) | (preFlg != 0 ? 1 : 0) into __state
            __state = (preCnt << 1) | (preFlg != 0 ? 1 : 0);
        }

        private static void PlayerUpdatePostfix(PlayerController __instance, int __state)
        {
            _currentUpdatingPlayer = null;
            int preCnt = __state >> 1;
            bool wasSkillActive = (__state & 1) != 0;

            int postCnt = PC_SkillCnt.Get(__instance);
            int postFlg = PC_SkillFlg.Get(__instance);

            // Case 1: Burst activated cleanly -> clear competing Animator triggers so animation never cancels
            if (!wasSkillActive && postFlg != 0)
            {
                _skillActiveSince = Time.time;
                ClearCompetingTriggers(PC_Animator.Get(__instance));
                return;
            }

            // Case 2: SkillCnt was decremented (e.g., via gamepad or race) BUT SkillFlg did NOT activate!
            // Guarantee ZERO wasted charges!
            if (postCnt < preCnt && postFlg == 0)
            {
                bool deadOrOver = PC_PlayerDefeat.Get(__instance) != 0 || PC_PlayerWin.Get(__instance) != 0;
                if (deadOrOver)
                {
                    // Refund charge
                    PC_SkillCnt.Set(__instance, preCnt);
                    PlayerStatus ps = PC_PlayerStatus.Get(__instance);
                    if (ps != null) ps.SetSkillCnt(preCnt);
                    GOS2ImprovePlugin.Log.LogInfo("[ShiftBurstFix] Refunded burst charge skipped during win/defeat.");
                }
                else
                {
                    // Force-execute burst immediately so the consumed charge ALWAYS produces full effect!
                    ForceExecuteBurst(__instance);
                    GOS2ImprovePlugin.Log.LogInfo("[ShiftBurstFix] Rescued consumed burst charge -> force-executed Shift burst!");
                }
            }
        }

        private static void ClearCompetingTriggers(Animator anim)
        {
            if (anim == null) return;
            for (int i = 0; i < CompetingTriggers.Length; i++)
            {
                anim.ResetTrigger(CompetingTriggers[i]);
            }
        }

        private static void ForceExecuteBurst(PlayerController pc)
        {
            PC_SkillFlg.Set(pc, 1);
            _skillActiveSince = Time.time;

            PlayerStatus ps = PC_PlayerStatus.Get(pc);
            if (ps != null)
            {
                ps.SetSkillFlg(1);
                ps.SetAnimestatus("SkillTrigger");
            }

            Animator anim = PC_Animator.Get(pc);
            if (anim != null)
            {
                ClearCompetingTriggers(anim);
                anim.SetTrigger("SkillTrigger");
            }

            Rigidbody2D rb = PC_Rigid2D.Get(pc);
            if (rb != null)
            {
                rb.constraints = RigidbodyConstraints2D.FreezePosition;
            }

            GameObject[] fires = GameObject.FindGameObjectsWithTag("EnemyFire");
            if (fires != null)
            {
                for (int i = 0; i < fires.Length; i++)
                {
                    if (fires[i] != null) UnityEngine.Object.Destroy(fires[i]);
                }
            }

            pc.Invoke("OnSkillArea", 0.2f);
            pc.Invoke("OffSkillArea", 0.3f);
        }
    }
}
