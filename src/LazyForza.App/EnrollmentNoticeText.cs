using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;
using static LazyForza.Modules.LapAnalysis.TrackEnrollmentStep;

namespace LazyForza.App;

internal static class EnrollmentNoticeText
{
    internal static EnrollmentPrompt Create(TrackEnrollmentProgress progress, bool speedWarning = false)
    {
        var category = progress.Step switch
        {
            Prepared or Learning or Rewound or Restarted or Incomplete or CircuitSaved or SprintSaved or RouteEnrolled or SaveFailed =>
                AppLocalization.Text("notice.track", "自定义赛道"),
            PitReady or PitLane or PitGap or PitEntry or PitExit or PitCorners or PitReadyToSave or PitSaved =>
                AppLocalization.Text("notice.pit", "维修区录入"),
            _ => AppLocalization.Text("notice.estate", "地产环道")
        };

        EnrollmentPrompt Hint(string key, string title, string instruction, EnrollmentTone tone = EnrollmentTone.Guidance) =>
            new(category, AppLocalization.Format($"notice.{key}.title", title, progress.Count, progress.Total),
                AppLocalization.Format($"notice.{key}.detail", instruction, progress.Count, progress.Total), tone);

        return progress.Step switch
        {
            FirstTrace or SecondTrace when speedWarning => Hint("TraceSpeed", "请降低描摹车速",
                "当前车速过快，无法采样。请保持 2–12 km/h。", EnrollmentTone.Attention),
            PitLane when speedWarning => Hint("PitSpeed", "请降低通道录入车速",
                "当前车速过快，无法采样。请保持 2–30 km/h。", EnrollmentTone.Attention),
            PitCorners when progress.Count == 0 => Hint("PitStartCorners", "定位换胎区角点",
                "每个角点停稳约 1 秒再记录。\n按同一方向绕行，至少记录 4 个角点。"),
            PitCorners when progress.Count >= 4 => Hint("PitInvalidCorners", "检查换胎区边界",
                "请核对角点顺序和面积，必要时清空重录。", EnrollmentTone.Attention),
            Prepared => Hint("Prepared", "已准备录入",
                "进入目标赛事，正常起步即可开始采集。"),
            Learning => Hint("Learning", "正在采集路线",
                "完整跑完一圈或驶过终点。请勿倒带或传送。"),
            Rewound => Hint("Rewound", "本次轨迹已重置",
                "重新通过起点。点到点赛事请从起点重跑。", EnrollmentTone.Attention),
            Restarted => Hint("Restarted", "已重新开始采集",
                "沿当前路线完整跑一圈，途中不要倒带。"),
            Incomplete => Hint("Incomplete", "路线未录完整",
                "仍在等待下一场比赛。可回到赛道页取消录入。", EnrollmentTone.Attention),
            CircuitSaved => Hint("CircuitSaved", "环道已保存",
                "下一圈开始计时。可在赛道页重命名。", EnrollmentTone.Saved),
            SprintSaved => Hint("SprintSaved", "点到点路线已保存",
                "下次参赛时可自动识别。可在赛道页重命名。", EnrollmentTone.Saved),
            RouteEnrolled => Hint("RouteEnrolled", "已收录到个人赛道库",
                "已有圈速已保留。可在赛道页重命名。", EnrollmentTone.Saved),
            SaveFailed => Hint("SaveFailed", "赛道未保存",
                "请检查数据目录和剩余空间，再重新添加赛道。", EnrollmentTone.Attention),
            TraceReady => Hint("TraceReady", "准备描摹起终点线",
                "将车停在横线一端，回到向导开始第一次描摹。"),
            FirstTrace => Hint("FirstTrace", "第一次描摹",
                "沿横线以 2–12 km/h 驶到另一端。\n停车后，回到向导结束描摹。"),
            FirstTraceComplete => Hint("FirstTraceComplete", "第一次描摹完成",
                "在横线另一端掉头，回到向导开始反向描摹。"),
            SecondTrace => Hint("SecondTrace", "反向描摹",
                "沿原横线以 2–12 km/h 驶回起点。\n停车后，回到向导停止描摹并拟合。"),
            TraceRejected => Hint("TraceRejected", "两次描摹未能对齐",
                "请沿同一条横线重新往返，覆盖完整赛道宽度。", EnrollmentTone.Attention),
            DirectionReady => Hint("DirectionReady", "起终点线已确认",
                "驶到起终点线前方，在向导中开始方向采样。"),
            Direction => Hint("Direction", "正在采集比赛方向",
                "按比赛方向直穿起终点线。\n继续直行至少 10 米后再停止采样。"),
            ReferenceReady => Hint("ReferenceReady", "比赛方向已确认",
                "在向导中开始参考圈录入，再正向通过起终点线。"),
            WaitingForReference => Hint("WaitingForReference", "等待参考圈起点",
                "沿比赛方向通过起终点线，过线后开始录入。"),
            Reference => Hint("Reference", "正在录入参考圈",
                "完整跑一圈。再次正向过线后，继续跑验证圈。"),
            ValidationReady => Hint("ValidationReady", "参考圈已恢复",
                "在向导中点击重试验证圈，再正向过线。"),
            WaitingForValidation => Hint("WaitingForValidation", "等待验证圈起点",
                "参考圈已保留。按比赛方向过线开始验证。"),
            Validation => Hint("Validation", "正在验证路线",
                "请依次通过 {1} 个检查点，再正向过线。\n验证通过后自动保存。"),
            ReferenceInterrupted => Hint("ReferenceInterrupted", "参考圈已中断",
                "下一次正向通过起终点线时，重新录入参考圈。", EnrollmentTone.Attention),
            ValidationInterrupted => Hint("ValidationInterrupted", "验证圈已中断",
                "参考圈已保留。下一次正向过线重新验证。", EnrollmentTone.Attention),
            ValidationFailed => Hint("ValidationFailed", "验证未通过",
                "已通过 {0}/{1} 个检查点。请回到向导重试验证圈。", EnrollmentTone.Attention),
            EstateSaved => Hint("EstateSaved", "地产环道已保存",
                "验证通过。可在赛道页选择这条环道并开启计时。", EnrollmentTone.Saved),
            RevisionReady => Hint("RevisionReady", "新起终点线已确认",
                "回到向导检查预览并保存。原赛道暂未更改。"),
            RevisionSaved => Hint("RevisionSaved", "起终点线已更新",
                "下次启用这条环道时将使用新的起终点线。", EnrollmentTone.Saved),
            EstateFailed => Hint("EstateFailed", "录入已中断",
                "请回到录入向导查看原因，再重新开始。", EnrollmentTone.Attention),
            PitReady => Hint("PitReady", "准备录入通道",
                "驶到分流点前，回到向导开始录入维修区通道。"),
            PitLane => Hint("PitLane", "正在录入通道",
                "以 2–30 km/h 沿通道中心行驶。\n驶过并道点后，停车并结束录入。"),
            PitGap => Hint("PitGap", "通道轨迹有断点",
                "请从分流点前开始，以 2–30 km/h 连续重录通道。", EnrollmentTone.Attention),
            PitEntry => Hint("PitEntry", "定位入口线",
                "在入口线中心停稳约 1 秒，回到向导确认。"),
            PitExit => Hint("PitExit", "定位出口线",
                "在出口线中心停稳约 1 秒，回到向导确认。"),
            PitCorners => Hint("PitCorners", "换胎区已记录 {0} 个角点",
                "沿同一方向驶向下一个角点。\n停稳约 1 秒后，回到向导记录角点。"),
            PitReadyToSave => Hint("PitReadyToSave", "维修区已可保存",
                "回到向导检查预览，确认无误后保存。"),
            PitSaved => Hint("PitSaved", "维修区已保存",
                "已更新这条环道的维修区。", EnrollmentTone.Saved),
            _ => throw new ArgumentOutOfRangeException(nameof(progress))
        };
    }
}
