using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;

// 車庫などの寸法を一定に保ち、敷地だけを変えたときの本棟の輪郭を本編の配置計画で調べる。
public static class EmergencyServicesQA
{
    static float Area(Vector2[] ring)
    {
        float sum = 0;
        for (int i = 0; i < ring.Length; i++)
        {
            var a = ring[i];
            var b = ring[(i + 1) % ring.Length];
            sum += a.x * b.y - a.y * b.x;
        }
        return sum * .5f;
    }

    public static void Run()
    {
        var args = Environment.GetCommandLineArgs();
        string root = args[Array.IndexOf(args, "-sourceRoot") + 1];
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            foreach (string dir in new[] { "Temp/bin/Debug", "Library/ScriptAssemblies", "Assets/Plugins" })
            {
                string file = Path.Combine(root, dir, new AssemblyName(e.Name).Name + ".dll");
                if (File.Exists(file)) return Assembly.LoadFrom(file);
            }
            return null;
        };
        var layout = Assembly.LoadFrom(root + "/Temp/bin/Debug/Assembly-CSharp.dll").GetType("OpenSpaceLayout");
        var plan = layout.GetMethod("EmergencyServices", BindingFlags.Static | BindingFlags.NonPublic);
        bool Inside(Vector2[] lot, Vector2[] ring) =>
            (bool)layout.GetMethod("ContainsPolygon").Invoke(null, new object[] { lot, ring });
        object Field(object obj, string name) => obj.GetType().GetField(name).GetValue(obj);
        Vector2[] Lot(float w, float d, float cut = 0) => new[]
            { new Vector2(-w,-d), new Vector2(w,-d), new Vector2(w-cut,d), new Vector2(-w,d) };
        var sizes = new Dictionary<string, Vector2>
        {
            ["site_main"] = new Vector2(15, 15),
            ["site_annex"] = new Vector2(6, 5),
        };
        foreach (int variant in new[] { 1051, 1052, 1053 })
        foreach (bool alternate in new[] { false, true })
        {
            sizes["site_garage"] = variant == 1052 ? new Vector2(17, 15) : new Vector2(9, 10);
            void Check(bool ok, string message)
            {
                if (!ok) throw new Exception($"a{variant} alternate={alternate} {message}");
            }
            float Build(Vector2[] lot, int floors = 4)
            {
                var result = plan.Invoke(null, new object[] { lot, .23f, sizes, variant, alternate, floors, 4f });
                var props = ((IEnumerable)Field(result, "Props")).Cast<object>().ToList();
                var body = props.Single(p => (string)Field(p, "Part") == "site_main");
                var ground = (Vector2[])Field(body, "GroundFloor");
                var upper = (Vector2[])Field(body, "Upper");
                Check(Inside(lot, ground) && Inside(lot, upper), "敷地境界を越える棟");
                Check((float)Field(body, "EntranceWidth") >= 3, "玄関なし");
                Check((int)Field(body, "Floors") == floors, "階数の不一致");
                if (floors == 1) Check(ground.SequenceEqual(upper), "平屋に上階の後退あり");
                if (Area(lot) >= 900)
                    Check(props.Any(p => (string)Field(p, "Part") == "site_garage"), "車庫なし");
                return Area(ground);
            }
            var large = Lot(32, 31);
            float area = Build(large);
            Check(area > 2 * Build(Lot(15, 15)), "敷地を広げても本棟が広がらない");
            Check(Build(Lot(32, 31, 24)) < .9f * area, "同じ外接矩形の台形で斜辺を無視");
            var rotated = large.Select(p => new Vector2(.6f*p.x-.8f*p.y, .8f*p.x+.6f*p.y)).ToArray();
            Check(Mathf.Abs(Build(rotated) - area) < .01f, "回転で面積が変化");
            Build(Lot(6, 5), 1);
        }
        Debug.Log("PASS EmergencyServicesQA");
    }
}
