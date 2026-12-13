using System;
using System.Collections.Generic;
using System.Reflection;

// 直接对编译产物 TownComprehensiveServices.dll 做反射验证，不复制一份算法来"自证"。
// 目标：
//  1) GetInstallmentParts 用「剩余本金」而不是「原始本金」；
//  2) 逐期摊还后总还款额 = 本金 + 合理利息（1000/3 期@10% 应约 1200，而不是 2078）；
//  3) 每期金额单调不增；
//  4) 最后一期后剩余本金恰好归零（不会剩尾款）。
internal static class Program
{
    private static int Main(string[] args)
    {
        string dll = args.Length > 0
            ? args[0]
            : @"C:\Users\86249\Desktop\骑砍2\Modules\TownComprehensiveServices\bin\Win64_Shipping_Client\TownComprehensiveServices.dll";

        Assembly asm = Assembly.LoadFrom(dll);
        Type loanService = asm.GetType("TownComprehensiveServices.Services.LoanService", true);
        Type loanRec = loanService.GetNestedType("LoanRec", BindingFlags.NonPublic);
        if (loanRec == null) { Console.WriteLine("FAIL: 找不到 LoanRec"); return 2; }

        MethodInfo parts = loanService.GetMethod("GetInstallmentParts",
            BindingFlags.NonPublic | BindingFlags.Static);
        if (parts == null) { Console.WriteLine("FAIL: 找不到 GetInstallmentParts"); return 2; }

        int failures = 0;
        failures += RunCase(loanRec, parts, principal: 1000, periods: 3, rate: 0.10f);
        failures += RunCase(loanRec, parts, principal: 1000, periods: 6, rate: 0.05f);
        failures += RunCase(loanRec, parts, principal: 1000, periods: 12, rate: 0.03f);
        failures += RunCase(loanRec, parts, principal: 250, periods: 12, rate: 0.05f);
        failures += RunParse(loanRec);

        Console.WriteLine(failures == 0 ? "== ALL PASS" : "== FAILURES: " + failures);
        return failures == 0 ? 0 : 1;
    }

    // 旧档兼容：7 段（无逾期起始）与 9 段（无 balance）都必须能读，
    // 且 Balance 兜底为 Principal（旧档本金从未摊销，这就是真实欠款）。
    private static int RunParse(Type loanRec)
    {
        MethodInfo parse = loanRec.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static);
        if (parse == null) { Console.WriteLine("FAIL: 找不到 LoanRec.Parse"); return 1; }

        int bad = 0;
        string[] old7 = "h1|1000|3|0.1|100|0|0".Split('|');
        string old7s = string.Join("|", old7);
        string[] old9 = "h1|1000|2|0.1|150|200|30|120|1".Split('|');
        string old9s = string.Join("|", old9);
        string new10 = "h1|1000|2|0.1|150|200|30|120|1|640";

        foreach (KeyValuePair<string, string> c in new[]
        {
            new KeyValuePair<string, string>("7段旧档", old7s),
            new KeyValuePair<string, string>("9段旧档", old9s),
            new KeyValuePair<string, string>("10段新档", new10),
        })
        {
            object rec = parse.Invoke(null, new object[] { "1", c.Value });
            if (rec == null) { Console.WriteLine("  FAIL: " + c.Key + " 解析为 null"); bad++; continue; }
            int bal = (int)loanRec.GetField("Balance").GetValue(rec);
            int prin = (int)loanRec.GetField("Principal").GetValue(rec);
            int per = (int)loanRec.GetField("RemainingPeriods").GetValue(rec);
            int pen = (int)loanRec.GetField("TotalPenalty").GetValue(rec);
            Console.WriteLine("  " + c.Key + " → 本金=" + prin + " 剩余本金=" + bal
                + " 剩" + per + "期 罚息=" + pen);
            if (c.Key == "10段新档" && bal != 640) { Console.WriteLine("    FAIL: 新档 Balance 应=640"); bad++; }
            if (c.Key != "10段新档" && bal != prin) { Console.WriteLine("    FAIL: 旧档 Balance 应兜底=本金"); bad++; }
        }
        return bad;
    }

    private static int RunCase(Type loanRec, MethodInfo parts,
        int principal, int periods, float rate)
    {
        object rec = Activator.CreateInstance(loanRec, true);
        Set(loanRec, rec, "Principal", principal);
        Set(loanRec, rec, "Balance", principal);
        Set(loanRec, rec, "RemainingPeriods", periods);
        Set(loanRec, rec, "RatePerPeriod", rate);

        int remaining = principal;
        int periodsLeft = periods;
        int total = 0;
        int prevPayment = int.MaxValue;
        bool monotonic = true;
        int guard = 0;

        Console.WriteLine("--- 本金 " + principal + " / " + periods + " 期 / 期利率 " + rate);

        while (remaining > 0 && guard++ < 100)
        {
            object[] a = new object[] { rec, 0, 0 };
            parts.Invoke(null, a);
            int principalPart = (int)a[1];
            int interestPart = (int)a[2];
            int payment = principalPart + interestPart;

            if (principalPart <= 0) { Console.WriteLine("  FAIL: 本金部分为 0，卡死"); return 1; }
            if (payment > prevPayment) { monotonic = false; }
            if (remaining > principalPart) { remaining -= principalPart; } else { remaining = 0; }
            periodsLeft--;
            if (periodsLeft < 0) { periodsLeft = 0; }
            total += payment;
            prevPayment = payment;

            Console.WriteLine("  本期=" + payment + "（本金" + principalPart + " 利息" + interestPart
                + "）剩余本金=" + remaining);

            Set(loanRec, rec, "Balance", remaining);
            Set(loanRec, rec, "RemainingPeriods", periodsLeft);
            if (periodsLeft == 0 && remaining > 0)
            {
                // 期数用尽仍有余额：按约定下一期一次还清（n<=0 视为 1）
                continue;
            }
        }

        int ok = 0;
        // 上限：等额本金总利息 ≈ principal × rate × (periods+1)/2，留 10% 余量
        double expectedMax = principal + principal * rate * (periods + 1) / 2.0 * 1.10 + periods;
        Console.WriteLine("  合计=" + total + "  上限=" + expectedMax.ToString("0"));
        if (total > expectedMax)
        {
            Console.WriteLine("  FAIL: 总还款超上限（疑似仍按原始本金计息）");
            ok++;
        }
        if (total < principal)
        {
            Console.WriteLine("  FAIL: 总还款小于本金");
            ok++;
        }
        if (!monotonic)
        {
            Console.WriteLine("  FAIL: 每期金额出现上升");
            ok++;
        }
        if (remaining != 0)
        {
            Console.WriteLine("  FAIL: 循环结束仍有剩余本金 " + remaining);
            ok++;
        }
        Console.WriteLine("  循环次数=" + guard + "（应为 " + periods + "）");
        if (guard != periods)
        {
            Console.WriteLine("  WARN: 期数不一致");
        }
        return ok;
    }

    private static void Set(Type t, object obj, string field, object value)
    {
        FieldInfo f = t.GetField(field, BindingFlags.Public | BindingFlags.Instance);
        if (f == null) { throw new Exception("缺字段 " + field); }
        f.SetValue(obj, value);
    }
}
