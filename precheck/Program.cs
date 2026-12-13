using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;

internal static class Program
{
    private const string GameDir =
        @"G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord";

    private const string ModDll =
        @"C:\Users\86249\Desktop\骑砍2\Modules\TownComprehensiveServices\bin\Win64_Shipping_Client\TownComprehensiveServices.dll";

    private const string WorkingDir = @"C:\Users\86249\Desktop\骑砍2";

    private static string _binDir;

    private static void Main()
    {
        _binDir = Path.Combine(GameDir, "bin", "Win64_Shipping_Client");
        AppDomain.CurrentDomain.AssemblyResolve += Resolve;

        Assembly mod = Assembly.LoadFrom(ModDll);
        Console.WriteLine("TownComprehensiveServices 版本: " + mod.GetName().Version);

        // --- 1) 目标方法存在性（补丁失效最常见的原因就是这里对不上） ---
        Check("PartyCharacterVM.InitializeUpgrades",
            "TaleWorlds.CampaignSystem.ViewModelCollection.Party.PartyCharacterVM", "InitializeUpgrades");
        Check("PartyCharacterVM.Troop.set",
            "TaleWorlds.CampaignSystem.ViewModelCollection.Party.PartyCharacterVM", "set_Troop");
        Check("UpgradeTargetVM.ExecuteUpgrade",
            "TaleWorlds.CampaignSystem.ViewModelCollection.Party.UpgradeTargetVM", "ExecuteUpgrade");
        Check("PartyScreenLogic.UpgradeTroop",
            "TaleWorlds.CampaignSystem.Party.PartyScreenLogic", "UpgradeTroop");
        Check("PartyScreenLogic.RecruitPrisoner",
            "TaleWorlds.CampaignSystem.Party.PartyScreenLogic", "RecruitPrisoner");
        Check("PartyBase.OnXpChanged",
            "TaleWorlds.CampaignSystem.Party.PartyBase", "OnXpChanged");

        // --- 2) 真 PatchAll（Harmony 会逐个补丁类校验签名/参数名） ---
        var harmony = new Harmony("TownComprehensiveServices.precheck");
        try
        {
            harmony.PatchAll(mod);
            Console.WriteLine("PatchAll: 成功");
        }
        catch (Exception e)
        {
            Console.WriteLine("PatchAll: 失败 " + e.GetType().Name + " -> " + e.Message);
        }

        var patched = harmony.GetPatchedMethods().ToList();
        Console.WriteLine("命中方法数: " + patched.Count);
        foreach (MethodBase m in patched)
        {
            Console.WriteLine("  命中 " + m.DeclaringType.FullName + "." + m.Name);
        }

        // --- 3) __state 传递自检（Prefix -> Finalizer），失败会让 _suppress 永久卡住 ---
        StateTest.Run();

        // --- 4) PrefabExtension xpath 命中检查（注入失败会静默，必须离线验） ---
        XPathCheck.Run();
    }

    internal static class XPathCheck
    {
        public static void Run()
        {
            string prefab = Path.Combine(GameDir, "Modules", "SandBox", "GUI", "Prefabs", "Party", "PartyScreen.xml");

            // 1) 顶部经验池条：根级最后子元素（Append 后插到根 Children 末尾）
            Dump(prefab, "descendant::PartyScreenWidget[@Id='PartyScreen']/Children/*[last()]");

            // 2) 底部经验消耗行：插到 TradeLabelContainer 之后（同一 ListPanel 内）
            Dump(prefab, "descendant::PartyScreenWidget[@Id='PartyScreen']/Children/ListPanel"
                + "[Children/Widget[@Id='TradeLabelContainer']]/Children/Widget[@Id='TradeLabelContainer']");

            // 3) 交易界面售卖/捐赠开关：Prepend 到 TradeLabelContainer 之前
            string inventory = Path.Combine(GameDir, "Modules", "SandBox", "GUI", "Prefabs", "Inventory", "Inventory.xml");
            Dump(inventory, "descendant::Widget[@Id='TradeLabelContainer']");

            // 4) 大地图任务面板：Prepend 到 MapBarScreenCenterScopeTarget 之前
            string mapBar = Path.Combine(GameDir, "Modules", "SandBox", "GUI", "Prefabs", "Map", "MapBar.xml");
            Dump(mapBar, "descendant::Widget[@Id='MapBarScreenCenterScopeTarget']");

            // 5) 注入文件根元素检查：RemoveRootNode=false 时整个根元素会被当成控件插入，
            //    根元素写成 <PrefabExtension> 之类的外壳会静默失败（v0.6.7/0.6.8 踩过）。
            CheckInsertRoots();
        }

        private static void CheckInsertRoots()
        {
            string dir = Path.Combine(WorkingDir, "Modules", "TownComprehensiveServices", "GUI", "PrefabExtensions");
            Console.WriteLine("---- 注入文件根元素（必须是被插入的控件本身）");
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*.xml"))
                {
                    var doc = new System.Xml.XmlDocument();
                    doc.Load(f);
                    string root = doc.DocumentElement == null ? "(无根元素)" : doc.DocumentElement.Name;
                    bool bad = root == "PrefabExtension" || root == "PrefabExtensionText";
                    Console.WriteLine("  " + Path.GetFileName(f) + " -> 根=" + root + (bad ? "   <<< 错误：包了外壳" : ""));
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("  根元素检查异常: " + e.Message);
            }
        }

        private static void Dump(string prefab, string xpath)
        {
            Console.WriteLine("---- xpath: " + xpath);
            try
            {
                var doc = new System.Xml.XmlDocument();
                doc.Load(prefab);

                var nodes = doc.SelectNodes(xpath);
                Console.WriteLine("xpath 命中节点数: " + (nodes == null ? -1 : nodes.Count));
                if (nodes != null)
                {
                    foreach (System.Xml.XmlNode n in nodes)
                    {
                        System.Xml.XmlElement e = n as System.Xml.XmlElement;
                        string id = e != null && e.HasAttribute("Id") ? e.GetAttribute("Id") : "(无Id)";
                        string text = e != null && e.HasAttribute("Text") ? e.GetAttribute("Text") : "";
                        Console.WriteLine("  命中节点: " + n.Name + " Id=" + id + " Text=" + text);

                        // 父链：Append 会插到这个节点的「同级后面」，所以要确认父容器是谁
                        var chain = new System.Text.StringBuilder();
                        for (System.Xml.XmlNode p = n.ParentNode; p != null; p = p.ParentNode)
                        {
                            System.Xml.XmlElement pe = p as System.Xml.XmlElement;
                            chain.Insert(0, "/" + p.Name
                                + (pe != null && pe.HasAttribute("Id") ? "[Id=" + pe.GetAttribute("Id") + "]" : ""));
                        }
                        Console.WriteLine("    父链: " + chain);
                    }
                }
            }
            catch (Exception e)
            {
                Console.WriteLine("xpath 检查异常: " + e.Message);
            }
        }
    }

    // __state 自检用（NoInlining：否则极简方法会被 JIT 内联，Harmony 看不到调用点）
    public static class StateTarget
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static int Run(int x) { return x * 2; }
    }

    [HarmonyPatch(typeof(StateTarget), "Run")]
    internal static class StatePatch
    {
        private static bool _seenInFinalizer;

        static void Prefix(ref bool __state) { __state = true; }

        static void Postfix(bool __state)
        {
            if (__state) { _seenInFinalizer = true; }
        }

        static void Finalizer(bool __state)
        {
            Console.WriteLine("__state 传递: " + (__state ? "OK（Finalizer 收到 true）" : "失败（收到 false）"));
            if (__state && _seenInFinalizer) { Console.WriteLine("__state Postfix 可见: OK"); }
        }
    }

    internal static class StateTest
    {
        public static void Pre(ref bool __state)
        {
            __state = true;
            Console.WriteLine("__state 自检: Prefix 执行");
        }

        public static void Post(bool __state)
        {
            Console.WriteLine("__state 自检: Postfix 执行, state=" + __state);
        }

        public static void Fin(bool __state)
        {
            Console.WriteLine("__state 自检: Finalizer 执行, state=" + __state);
        }

        public static void Run()
        {
            try
            {
                var h = new Harmony("precheck.state");
                MethodInfo m = typeof(StateTarget).GetMethod("Run");
                h.Patch(m,
                    new HarmonyMethod(typeof(StateTest).GetMethod("Pre")),
                    new HarmonyMethod(typeof(StateTest).GetMethod("Post")),
                    null,
                    new HarmonyMethod(typeof(StateTest).GetMethod("Fin")));

                int r = StateTarget.Run(21);
                Console.WriteLine("__state 自检方法返回值: " + r);
            }
            catch (Exception e)
            {
                Console.WriteLine("__state 自检异常: " + e.Message);
            }
        }
    }

    private static void Check(string label, string typeName, string methodName)
    {
        Type t = FindType(typeName);
        if (t == null) { Console.WriteLine("[缺] 类型 " + label); return; }
        MethodInfo m = t.GetMethod(methodName,
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Console.WriteLine((m != null ? "[OK] " : "[缺] ") + label);
    }

    private static Type FindType(string fullName)
    {
        Assembly asm = Assembly.LoadFrom(Path.Combine(_binDir, "TaleWorlds.CampaignSystem.ViewModelCollection.dll"));
        Type t = asm.GetType(fullName, false);
        if (t != null) { return t; }

        asm = Assembly.LoadFrom(Path.Combine(_binDir, "TaleWorlds.CampaignSystem.dll"));
        t = asm.GetType(fullName, false);
        if (t != null) { return t; }

        foreach (string f in Directory.GetFiles(_binDir, "TaleWorlds.*.dll"))
        {
            try
            {
                t = Assembly.LoadFrom(f).GetType(fullName, false);
                if (t != null) { return t; }
            }
            catch (Exception) { }
        }
        return null;
    }

    private static Assembly Resolve(object sender, ResolveEventArgs args)
    {
        string name = new AssemblyName(args.Name).Name;
        string p = Path.Combine(_binDir, name + ".dll");
        if (File.Exists(p)) { return Assembly.LoadFrom(p); }

        string mp = Path.Combine(GameDir, "Modules", name, "bin", "Win64_Shipping_Client", name + ".dll");
        if (File.Exists(mp)) { return Assembly.LoadFrom(mp); }
        return null;
    }
}
