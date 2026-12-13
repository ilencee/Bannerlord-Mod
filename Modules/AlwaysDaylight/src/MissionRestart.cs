using System;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace AlwaysDaylight
{
    /// <summary>
    /// v1.1.0：战斗中修改锁定时刻时，经玩家确认后结束当前野战并按新时刻重新进入。
    ///
    /// 为什么需要重开：引擎没有把完整 AtmosphereInfo 应用到已加载场景的接口，
    /// 只有重新创建任务时才会走 GetAtmosphereModel -> AtmosphereOnCampaign 的完整烘焙流程。
    /// 玩家手动“撤退再进”走的就是这条路径；这里只是把玩家手动操作自动化。
    ///
    /// 只处理野战（FieldBattle）。城镇/围城等场景不会自动重开，避免误伤战役状态。
    /// 敌人 party 在进场烘焙大气时记录；若拿不到则拒绝自动重开。
    /// </summary>
    internal static class MissionRestart
    {
        private const int MaxPendingRestartFrames = 900; // ~15s at 60fps
        private static MobileParty _enemy;
        private static bool _pendingRestart;
        private static int _pendingRestartFrames;
        private static bool _confirmPending;

        /// <summary>进场时记录当前野战的敌方队伍（只读战役层状态，不改任何东西）。</summary>
        internal static void RememberFieldBattleEnemy()
        {
            if (Mission.Current == null) { return; }
            if (_enemy != null && _enemy.IsActive) { return; } // 每场任务只记录一次
            MapEvent ev = MapEvent.PlayerMapEvent;
            if (ev == null || !ev.IsFieldBattle) { return; }
            if (MobileParty.MainParty == null) { return; }

            _enemy = null;
            foreach (PartyBase party in ev.InvolvedParties)
            {
                MobileParty mp = party == null ? null : party.MobileParty;
                if (mp != null && mp != MobileParty.MainParty && mp.IsActive)
                {
                    _enemy = mp;
                    Diagnostics.ClockEvent("remember field battle enemy -> " + mp.StringId);
                    return;
                }
            }
        }

        /// <summary>战斗中改时刻：弹窗确认。取消=完全不修改。</summary>
        internal static void ProposeHour(float newHour, Action onChanged, Action<float> apply)
        {
            if (_confirmPending) { return; }

            bool canRestart = Mission.Current != null && _enemy != null && _enemy.IsActive
                && MapEvent.PlayerMapEvent != null && MapEvent.PlayerMapEvent.IsFieldBattle;

            string body = canRestart
                ? "战斗中修改锁定时刻需要重新开始当前野战，才能按新时刻生成完全原版的光照。"
                  + "确认将结束当前战斗并立即重新进入；战场状态会重置。"
                : "战斗中修改锁定时刻不会立即改变当前场景。确认后新时刻将在下次进入战斗时生效。";

            _confirmPending = true;
            try
            {
                InformationManager.ShowInquiry(new InquiryData(
                    "应用锁定时刻",
                    body,
                    true,
                    true,
                    "确定",
                    "取消",
                    () =>
                    {
                        _confirmPending = false;
                        if (apply != null) { apply(newHour); }
                        else { DaylightRuntime.VisualHour = newHour; }
                        if (canRestart) { RequestRestart(); }
                        else
                        {
                            InformationManager.DisplayMessage(new InformationMessage(
                                "锁定时刻已更新，将在下次进入战斗时生效。"));
                        }
                        if (onChanged != null) { onChanged(); }
                    },
                    () =>
                    {
                        _confirmPending = false;
                        if (onChanged != null) { onChanged(); } // 取消：getter 仍是旧值，滑块弹回
                    }), false);
            }
            catch (Exception e)
            {
                _confirmPending = false;
                Diagnostics.Error("MissionRestart.ProposeHour", e);
            }
        }

        /// <summary>确认后结束当前任务；下一帧任务清空时重新发起同一场野战。</summary>
        private static void RequestRestart()
        {
            Mission mission = Mission.Current;
            if (mission == null || _enemy == null || !_enemy.IsActive) { return; }

            try
            {
                _pendingRestart = true;
                _pendingRestartFrames = 0;
                mission.RetreatMission();
                Diagnostics.ClockEvent("mission ended for relight restart -> " + _enemy.StringId);
            }
            catch (Exception e)
            {
                _pendingRestart = false;
                _pendingRestartFrames = 0;
                Diagnostics.Error("MissionRestart.RequestRestart", e);
                InformationManager.DisplayMessage(new InformationMessage(
                    "无法自动重开战斗，新时刻将在下次进入战斗时生效。"));
            }
        }

        /// <summary>由 SubModule.OnApplicationTick 每帧调用。</summary>
        internal static void Tick()
        {
            if (!_pendingRestart)
            {
                // 战斗已结束且没有待重开任务时清掉缓存，避免下一场误用旧敌人。
                if (Mission.Current == null && _enemy != null) { _enemy = null; }
                return;
            }
            if (Mission.Current != null)
            {
                _pendingRestartFrames++;
                if (_pendingRestartFrames > MaxPendingRestartFrames)
                {
                    _pendingRestart = false;
                    _pendingRestartFrames = 0;
                    Diagnostics.ClockEvent("pending restart timed out");
                    InformationManager.DisplayMessage(new InformationMessage(
                        "自动重开等待超时，新时刻将在下次进入战斗时生效。"));
                }
                return;
            }

            _pendingRestart = false;
            _pendingRestartFrames = 0;
            MobileParty main = MobileParty.MainParty;
            if (main == null || _enemy == null || !_enemy.IsActive)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    "目标队伍已不可用，未能自动重开战斗。"));
                return;
            }

            try
            {
                StartBattleAction.ApplyStartBattle(main, _enemy);
                _enemy = null; // 新任务进场时会重新记录
                InformationManager.DisplayMessage(new InformationMessage(
                    "正在按新锁定时刻重新进入战斗。"));
                Diagnostics.ClockEvent("battle restarted for relight");
            }
            catch (Exception e)
            {
                Diagnostics.Error("MissionRestart.Tick", e);
                InformationManager.DisplayMessage(new InformationMessage(
                    "自动重开战斗失败，新时刻将在下次进入战斗时生效。"));
            }
        }
    }
}
