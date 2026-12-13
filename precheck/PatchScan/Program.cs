using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;

internal static class Program
{
    private const string GameModules =
        @"G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\Modules";

    private static readonly HashSet<string> SkipModules = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Native", "SandBox", "SandBoxCore", "StoryMode", "CustomBattle", "Multiplayer", "BirthAndDeath"
    };

    private static readonly HashSet<string> SkipDlls = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "0Harmony.dll", "Mono.Cecil.dll", "Mono.Cecil.Rocks.dll",
        "Mono.Cecil.Mdb.dll", "Mono.Cecil.Pdb.dll", "MonoMod.Core.dll",
        "MonoMod.Backports.dll", "MonoMod.Iced.dll", "MonoMod.ILHelpers.dll",
        "MonoMod.Utils.dll", "Newtonsoft.Json.dll"
    };

    private static readonly HashSet<string> MethodTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Normal", "Getter", "Setter", "Constructor", "StaticConstructor",
        "Infix", "Prefix", "Postfix", "Transpiler", "Finalizer", "ReversePatch", "ILManipulator"
    };

    private static void Main(string[] args)
    {
        string root = (args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal)) ? args[0] : GameModules;
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.Combine(root, "Bannerlord.Harmony", "bin", "Win64_Shipping_Client"));
        resolver.AddSearchDirectory(Path.Combine(root, "Bannerlord.UIExtenderEx", "bin", "Win64_Shipping_Client"));
        resolver.AddSearchDirectory(Path.Combine(root, "Bannerlord.MBOptionScreen", "bin", "Win64_Shipping_Client"));
        resolver.AddSearchDirectory(Path.Combine(root, "Bannerlord.ButterLib", "bin", "Win64_Shipping_Client"));
        resolver.AddSearchDirectory(@"G:\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord\bin\Win64_Shipping_Client");
        foreach (string d in Directory.GetDirectories(root))
        {
            resolver.AddSearchDirectory(Path.Combine(d, "bin", "Win64_Shipping_Client"));
        }

        var readerParameters = new ReaderParameters { AssemblyResolver = resolver };

        if (args.Length > 0 && args[0] == "--manual")
        {
            string pattern = args.Length > 1 ? args[1] : "";
            foreach (string moduleDir in Directory.GetDirectories(root).OrderBy(x => x))
            {
                string moduleName = Path.GetFileName(moduleDir);
                if (pattern.Length > 0 && moduleName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string binDir = Path.Combine(moduleDir, "bin", "Win64_Shipping_Client");
                if (!Directory.Exists(binDir)) continue;
                foreach (string dll in Directory.GetFiles(binDir, "*.dll").OrderBy(x => x))
                {
                    if (SkipDlls.Contains(Path.GetFileName(dll))) continue;
                    AssemblyDefinition a;
                    try { a = AssemblyDefinition.ReadAssembly(dll, readerParameters); } catch { continue; }
                    foreach (TypeDefinition t in AllTypes(a))
                    {
                        foreach (MethodDefinition m in t.Methods)
                        {
                            if (!m.HasBody) continue;
                            bool usesHarmony = false;
                            var lits = new List<string>();
                            foreach (Mono.Cecil.Cil.Instruction ins in m.Body.Instructions)
                            {
                                if (ins.OpCode.Code == Mono.Cecil.Cil.Code.Call || ins.OpCode.Code == Mono.Cecil.Cil.Code.Callvirt)
                                {
                                    var mr = ins.Operand as MethodReference;
                                    if (mr != null && mr.DeclaringType != null)
                                    {
                                        string dt = mr.DeclaringType.FullName;
                                        if (dt.StartsWith("HarmonyLib.", StringComparison.Ordinal)) usesHarmony = true;
                                    }
                                }
                                else if (ins.OpCode.Code == Mono.Cecil.Cil.Code.Ldstr)
                                {
                                    lits.Add(ins.Operand as string ?? "");
                                }
                            }
                            if (!usesHarmony) continue;
                            Console.WriteLine(moduleName + "|" + Path.GetFileNameWithoutExtension(dll) + "|" + t.FullName + "|" + m.Name + "|" + string.Join(" ~ ", lits));
                        }
                    }
                    a.Dispose();
                }
            }
            Console.WriteLine("## SCAN_DONE");
            return;
        }

        if (args.Length > 0 && args[0] == "--attrs")
        {
            string pattern = args.Length > 1 ? args[1] : "";
            foreach (string moduleDir in Directory.GetDirectories(root).OrderBy(x => x))
            {
                string moduleName = Path.GetFileName(moduleDir);
                string binDir = Path.Combine(moduleDir, "bin", "Win64_Shipping_Client");
                if (!Directory.Exists(binDir)) continue;
                foreach (string dll in Directory.GetFiles(binDir, "*.dll").OrderBy(x => x))
                {
                    if (SkipDlls.Contains(Path.GetFileName(dll))) continue;
                    AssemblyDefinition a;
                    try { a = AssemblyDefinition.ReadAssembly(dll, readerParameters); } catch { continue; }
                    foreach (TypeDefinition t in AllTypes(a))
                    {
                        if (t.FullName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        foreach (MethodDefinition m in t.Methods)
                        {
                            var parts = new List<string>();
                            foreach (CustomAttribute ca in m.CustomAttributes)
                            {
                                var vals = ca.ConstructorArguments.Select(x => x.Value == null ? "null" : x.Value.ToString());
                                parts.Add(ca.AttributeType.Name + "(" + string.Join(",", vals) + ")");
                            }
                            if (parts.Count > 0)
                                Console.WriteLine(moduleName + "|" + t.FullName + "|" + m.Name + "|" + string.Join(" ", parts));
                        }
                        var tparts = new List<string>();
                        foreach (CustomAttribute ca in t.CustomAttributes)
                        {
                            var vals = ca.ConstructorArguments.Select(x => x.Value == null ? "null" : x.Value.ToString());
                            tparts.Add(ca.AttributeType.Name + "(" + string.Join(",", vals) + ")");
                        }
                        if (tparts.Count > 0)
                            Console.WriteLine(moduleName + "|" + t.FullName + "|<type>|" + string.Join(" ", tparts));
                    }
                    a.Dispose();
                }
            }
            Console.WriteLine("## SCAN_DONE");
            return;
        }

        if (args.Length > 0 && args[0] == "--find-call")
        {
            // --find-call <dll> <method name> [type filter]
            // 列出所有调用该方法（call/callvirt）的位置：CallerType.Method -> DeclType.Method
            string dllPath = args.Length > 1 ? args[1] : "";
            string target = args.Length > 2 ? args[2] : "";
            string typeFilter = args.Length > 3 ? args[3] : "";
            AssemblyDefinition a;
            try { a = AssemblyDefinition.ReadAssembly(dllPath, readerParameters); }
            catch (Exception ex) { Console.WriteLine("ERR read " + ex.GetType().Name); return; }

            int hits = 0;
            foreach (TypeDefinition t in AllTypes(a))
            {
                if (typeFilter.Length > 0 && t.FullName.IndexOf(typeFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (MethodDefinition m in t.Methods)
                {
                    if (!m.HasBody) continue;
                    foreach (Mono.Cecil.Cil.Instruction ins in m.Body.Instructions)
                    {
                        Mono.Cecil.MethodReference mr = ins.Operand as Mono.Cecil.MethodReference;
                        if (mr == null) continue;
                        if (mr.Name != target) continue;
                        string decl = mr.DeclaringType == null ? "?" : mr.DeclaringType.Name;
                        Console.WriteLine(t.FullName + "." + m.Name + "  ->  " + decl + "." + mr.Name);
                        hits++;
                    }
                }
            }
            Console.WriteLine("## HITS=" + hits);
            a.Dispose();
            return;
        }

        if (args.Length > 0 && args[0] == "--il")
        {
            // --il <dll> <type filter> <method name>  : 只打印调用序列与常量，够判断分支
            string dllPath = args.Length > 1 ? args[1] : "";
            string typeName = args.Length > 2 ? args[2] : "";
            string methodName = args.Length > 3 ? args[3] : "";
            AssemblyDefinition a;
            try { a = AssemblyDefinition.ReadAssembly(dllPath, readerParameters); }
            catch (Exception ex) { Console.WriteLine("ERR read " + ex.GetType().Name); return; }

            foreach (TypeDefinition t in AllTypes(a))
            {
                if (t.FullName.IndexOf(typeName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                foreach (MethodDefinition m in t.Methods)
                {
                    if (methodName.Length > 0 && m.Name != methodName) continue;
                    if (!m.HasBody) continue;
                    Console.WriteLine("== " + t.FullName + "." + m.Name);
                    foreach (Mono.Cecil.Cil.Instruction ins in m.Body.Instructions)
                    {
                        string op = ins.OpCode.Name;
                        if (op.StartsWith("call") || op.StartsWith("newobj") || op.StartsWith("ldftn")
                            || op == "ldc.i4.m1" || op.StartsWith("ldc.i4 ") || op.StartsWith("ldc.r4")
                            || op == "ldarg.0" || op.StartsWith("ret") || op.StartsWith("brtrue")
                            || op.StartsWith("brfalse") || op.StartsWith("ble") || op.StartsWith("bge")
                            || op.StartsWith("bgt") || op.StartsWith("blt") || op == "ceq" || op == "clt")
                        {
                            Mono.Cecil.MethodReference mr = ins.Operand as Mono.Cecil.MethodReference;
                            string operand = mr != null
                                ? (mr.DeclaringType == null ? mr.Name : mr.DeclaringType.Name + "." + mr.Name)
                                : (ins.Operand == null ? "" : ins.Operand.ToString());
                            Console.WriteLine("   " + op + " " + operand);
                        }
                    }
                }
            }
            a.Dispose();
            return;
        }

        if (args.Length > 0 && args[0] == "--type")
        {
            // --type <dll path> <type name substring>  : list members of a type
            string dllPath = args.Length > 1 ? args[1] : "";
            string typeName = args.Length > 2 ? args[2] : "";
            AssemblyDefinition a;
            try { a = AssemblyDefinition.ReadAssembly(dllPath, readerParameters); }
            catch (Exception ex) { Console.WriteLine("ERR read " + ex.GetType().Name); return; }
            foreach (TypeDefinition t in AllTypes(a))
            {
                if (t.FullName.IndexOf(typeName, StringComparison.OrdinalIgnoreCase) < 0) continue;
                Console.WriteLine("== " + t.FullName);
                foreach (FieldDefinition f in t.Fields.Where(x => x.IsStatic))
                    Console.WriteLine("   static field  " + f.FieldType.Name + " " + f.Name);
                foreach (PropertyDefinition p in t.Properties)
                    Console.WriteLine("   property      " + p.PropertyType.Name + " " + p.Name
                        + (p.GetMethod != null ? " {get;" : " {")
                        + (p.SetMethod != null && p.SetMethod.IsPublic ? " set;}" : "}"));
                foreach (MethodDefinition m in t.Methods.Where(x => x.IsStatic && x.IsPublic))
                {
                    string ps = string.Join(", ",
                        m.Parameters.Select(p => (p.ParameterType.Name + " " + p.Name)).ToArray());
                    Console.WriteLine("   static " + m.ReturnType.Name + " " + m.Name + "(" + ps + ")");
                }
            }
            a.Dispose();
            return;
        }

        if (args.Length > 0 && args[0] == "--strings")
        {
            string pattern = args.Length > 1 ? args[1] : "";
            foreach (string moduleDir in Directory.GetDirectories(root).OrderBy(x => x))
            {
                string moduleName = Path.GetFileName(moduleDir);
                string binDir = Path.Combine(moduleDir, "bin", "Win64_Shipping_Client");
                if (!Directory.Exists(binDir)) continue;
                foreach (string dll in Directory.GetFiles(binDir, "*.dll").OrderBy(x => x))
                {
                    if (SkipDlls.Contains(Path.GetFileName(dll))) continue;
                    AssemblyDefinition a;
                    try { a = AssemblyDefinition.ReadAssembly(dll, readerParameters); } catch { continue; }
                    foreach (TypeDefinition t in AllTypes(a))
                    {
                        if (t.FullName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        foreach (MethodDefinition m in t.Methods)
                        {
                            if (!m.HasBody) continue;
                            foreach (Mono.Cecil.Cil.Instruction ins in m.Body.Instructions)
                            {
                                if (ins.OpCode.Code == Mono.Cecil.Cil.Code.Ldstr)
                                {
                                    Console.WriteLine(moduleName + "|" + t.FullName + "|" + m.Name + "|" + ins.Operand);
                                }
                            }
                        }
                    }
                    a.Dispose();
                }
            }
            Console.WriteLine("## SCAN_DONE");
            return;
        }

        if (args.Length > 0 && args[0] == "--versions")
        {
            foreach (string moduleDir in Directory.GetDirectories(root).OrderBy(x => x))
            {
                string moduleName = Path.GetFileName(moduleDir);
                string binDir = Path.Combine(moduleDir, "bin", "Win64_Shipping_Client");
                if (!Directory.Exists(binDir)) continue;
                foreach (string dll in Directory.GetFiles(binDir, "*.dll").OrderBy(x => x))
                {
                    string name = Path.GetFileName(dll);
                    if (name.StartsWith("Mono.Cecil", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        AssemblyDefinition a = AssemblyDefinition.ReadAssembly(dll, readerParameters);
                        var refs = a.MainModule.AssemblyReferences
                            .Where(r => r.Name.IndexOf("Harmony", StringComparison.OrdinalIgnoreCase) >= 0
                                     || r.Name.IndexOf("UIExtender", StringComparison.OrdinalIgnoreCase) >= 0
                                     || r.Name.IndexOf("MCM", StringComparison.OrdinalIgnoreCase) >= 0)
                            .Select(r => r.Name + "=" + r.Version);
                        Console.WriteLine(string.Join("|", new[] {
                            moduleName, name, a.Name.Version.ToString(),
                            a.MainModule.Attributes.ToString(),
                            string.Join(",", refs)
                        }));
                        a.Dispose();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine(moduleName + "|" + name + "|ERR|" + ex.GetType().Name);
                    }
                }
            }
            Console.WriteLine("## SCAN_DONE");
            return;
        }

        foreach (string moduleDir in Directory.GetDirectories(root).OrderBy(x => x))
        {
            string moduleName = Path.GetFileName(moduleDir);
            if (SkipModules.Contains(moduleName)) continue;

            string binDir = Path.Combine(moduleDir, "bin", "Win64_Shipping_Client");
            if (!Directory.Exists(binDir)) continue;

            foreach (string dll in Directory.GetFiles(binDir, "*.dll").OrderBy(x => x))
            {
                if (SkipDlls.Contains(Path.GetFileName(dll))) continue;
                if (Path.GetFileName(dll).StartsWith("MonoMod", StringComparison.OrdinalIgnoreCase)) continue;

                AssemblyDefinition asm;
                try { asm = AssemblyDefinition.ReadAssembly(dll, readerParameters); }
                catch { continue; }

                try
                {
                    ScanAssembly(moduleName, dll, asm);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("## ERR " + moduleName + "/" + Path.GetFileName(dll) + " : " + ex.GetType().Name);
                }
                finally
                {
                    asm.Dispose();
                }
            }
        }

        Console.WriteLine("## SCAN_DONE");
    }

    private static void ScanAssembly(string moduleName, string dll, AssemblyDefinition asm)
    {
        foreach (TypeDefinition type in AllTypes(asm))
                    {
                        var classTargets = new List<Target>();
                        foreach (CustomAttribute ca in type.CustomAttributes)
                        {
                            if (ca.AttributeType.Name.StartsWith("HarmonyPatch", StringComparison.Ordinal))
                                classTargets.Add(Parse(ca));
                        }

                        foreach (MethodDefinition method in type.Methods)
                        {
                            var methodTargets = new List<Target>();
                            foreach (CustomAttribute ca in method.CustomAttributes)
                            {
                                if (ca.AttributeType.Name.StartsWith("HarmonyPatch", StringComparison.Ordinal))
                                    methodTargets.Add(Parse(ca));
                            }

                            List<Target> use = methodTargets.Count > 0 ? methodTargets : classTargets;
                            if (methodTargets.Count > 0 && classTargets.Count > 0)
                            {
                                // classic pattern: [HarmonyPatch(typeof(T))] on class + [HarmonyPatch("Method")] on member
                                Target merged = new Target();
                                merged.TypeName = methodTargets[0].TypeName.Length > 0 ? methodTargets[0].TypeName : classTargets[0].TypeName;
                                merged.Member = methodTargets[0].Member.Length > 0 ? methodTargets[0].Member : classTargets[0].Member;
                                merged.Kind = methodTargets[0].Kind.Length > 0 ? methodTargets[0].Kind : classTargets[0].Kind;
                                use = new List<Target> { merged };
                            }
                            foreach (Target t in use)
                            {
                                Console.WriteLine(string.Join("|", new[]
                                {
                                    moduleName,
                                    Path.GetFileNameWithoutExtension(dll),
                                    type.FullName,
                                    method.Name,
                                    t.TypeName,
                                    t.Member,
                                    t.Kind
                                }));
                            }
                        }
                    }
    }

    private sealed class Target
    {
        public string TypeName = "";
        public string Member = "";
        public string Kind = "";
    }

    private static IEnumerable<TypeDefinition> AllTypes(AssemblyDefinition asm)
    {
        var stack = new Stack<TypeDefinition>();
        foreach (TypeDefinition t in asm.MainModule.Types) stack.Push(t);
        while (stack.Count > 0)
        {
            TypeDefinition t = stack.Pop();
            yield return t;
            foreach (TypeDefinition n in t.NestedTypes) stack.Push(n);
        }
    }

    private static Target Parse(CustomAttribute ca)
    {
        var result = new Target();

        foreach (CustomAttributeArgument arg in ca.ConstructorArguments)
        {
            string tn = arg.Type.FullName;
            if (tn == "System.Type" || tn.EndsWith("TypeReference", StringComparison.Ordinal))
            {
                var tr = arg.Value as TypeReference;
                if (tr != null) result.TypeName = tr.Name;
            }
            else if (tn == "System.String")
            {
                string s = arg.Value as string ?? "";
                if (MethodTypes.Contains(s)) result.Kind = s;
                else if (result.Member.Length == 0) result.Member = s;
                else result.Member = result.Member + "/" + s;
            }
            else if (tn.EndsWith("MethodType", StringComparison.Ordinal))
            {
                result.Kind = arg.Value == null ? "" : arg.Value.ToString();
            }
        }

        foreach (CustomAttributeNamedArgument p in ca.Properties)
        {
            if (p.Name == "DeclaringType")
            {
                var tr = p.Argument.Value as TypeReference;
                if (tr != null) result.TypeName = tr.Name;
            }
            else if (p.Name == "MethodName")
            {
                result.Member = p.Argument.Value == null ? "" : p.Argument.Value.ToString();
            }
            else if (p.Name == "MethodType")
            {
                result.Kind = p.Argument.Value == null ? "" : p.Argument.Value.ToString();
            }
        }

        return result;
    }
}
