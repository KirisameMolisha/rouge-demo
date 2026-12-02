#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Rouge.Hub.EditorTools
{
    /// <summary>
    /// 极简 EditMode 测试执行器：本会话的 Unity MCP run_tests 工具不可用（unknown tool），
    /// 用反射直接执行 Rouge.Tests.EditMode 里的 NUnit [Test] 方法（工程内测试均为同步 [Test] + [SetUp]/[TearDown]）。
    /// 结果写 B:/Unity/EditMode_tests.txt。
    /// </summary>
    public static class EditModeTestRunner
    {
        public const string ResultPath = "B:/Unity/EditMode_tests.txt";
        private const string TestAssemblyName = "Rouge.Tests.EditMode";

        [MenuItem("Rouge/Phase 2.5/② 运行 EditMode 全量测试", false, 2502)]
        public static void RunFromMenu()
        {
            Run();
        }

        public static string Run()
        {
            StringBuilder sb = new StringBuilder();
            List<string> failures = new List<string>();
            int pass = 0;
            int fail = 0;
            int skip = 0;

            sb.AppendLine("# EditMode 全量测试 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("# 执行器：Rouge.Hub.EditorTools.EditModeTestRunner（反射执行 NUnit [Test]）");

            Assembly assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name == TestAssemblyName);
            if (assembly == null)
            {
                sb.AppendLine("FAIL | 找不到测试程序集 " + TestAssemblyName + "（可能未编译或被条件编译排除）");
                Write(sb.ToString());
                return "assembly-missing";
            }

            Type[] types = assembly.GetTypes();
            Array.Sort(types, delegate (Type a, Type b) { return string.CompareOrdinal(a.FullName, b.FullName); });

            foreach (Type type in types)
            {
                if (HasAttribute(type, "NUnit.Framework.IgnoreAttribute")) continue;

                MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                List<MethodInfo> tests = new List<MethodInfo>();
                List<MethodInfo> setups = new List<MethodInfo>();
                List<MethodInfo> teardowns = new List<MethodInfo>();
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo method = methods[i];
                    if (HasAttribute(method, "NUnit.Framework.TestAttribute")) tests.Add(method);
                    else if (HasAttribute(method, "NUnit.Framework.SetUpAttribute")) setups.Add(method);
                    else if (HasAttribute(method, "NUnit.Framework.TearDownAttribute")) teardowns.Add(method);
                }
                if (tests.Count == 0) continue;

                sb.AppendLine();
                sb.AppendLine("===== " + type.FullName + " (" + tests.Count + ") =====");
                for (int t = 0; t < tests.Count; t++)
                {
                    MethodInfo test = tests[t];
                    string id = type.Name + "." + test.Name;
                    object instance = null;
                    try
                    {
                        if (!test.IsStatic) instance = Activator.CreateInstance(type, true);
                        for (int s = 0; s < setups.Count; s++) setups[s].Invoke(instance, null);
                        test.Invoke(instance, null);
                        pass++;
                        sb.AppendLine("PASS | " + id);
                    }
                    catch (Exception ex)
                    {
                        Exception real = Unwrap(ex);
                        fail++;
                        failures.Add(id);
                        sb.AppendLine("FAIL | " + id + " | " + real.GetType().Name + ": " + OneLine(real.Message));
                        Debug.LogError("[EditModeTest] FAIL " + id + "\n" + real);
                    }
                    finally
                    {
                        for (int d = 0; d < teardowns.Count; d++)
                        {
                            try { teardowns[d].Invoke(instance, null); }
                            catch (Exception ex) { sb.AppendLine("NOTE | " + id + ".teardown | " + OneLine(Unwrap(ex).Message)); }
                        }
                    }
                }
            }

            sb.AppendLine();
            sb.AppendLine("# SUMMARY pass=" + pass + " fail=" + fail + " skip=" + skip + " total=" + (pass + fail + skip));
            if (failures.Count > 0) sb.AppendLine("# FAILED: " + string.Join(", ", failures.ToArray()));
            Write(sb.ToString());
            Debug.Log("[EditModeTest] pass=" + pass + " fail=" + fail + " skip=" + skip);
            return "pass=" + pass + " fail=" + fail;
        }

        private static bool HasAttribute(MemberInfo member, string attributeFullName)
        {
            object[] attributes = member.GetCustomAttributes(true);
            for (int i = 0; i < attributes.Length; i++)
            {
                if (attributes[i] != null && attributes[i].GetType().FullName == attributeFullName) return true;
            }
            return false;
        }

        private static Exception Unwrap(Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            return ex;
        }

        private static string OneLine(string text)
        {
            if (text == null) return string.Empty;
            return text.Replace("\r", " ").Replace("\n", " ");
        }

        private static void Write(string content)
        {
            try
            {
                File.WriteAllText(ResultPath, content, new UTF8Encoding(false));
                Debug.Log("[EditModeTest] 结果写入 " + ResultPath);
            }
            catch (Exception e)
            {
                Debug.LogError("[EditModeTest] 写结果失败: " + e);
            }
        }
    }
}
#endif
