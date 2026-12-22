using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

public static class TrafficAccidentsQA
{
    private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Run(Assembly source, Action<bool, string> check)
    {
        var constants = source.GetType("Constants", true);
        Func<string, int> bit = name => (int)constants.GetField(name).GetRawConstantValue();
        var managerType = source.GetType("TrafficAccidentEffectManager", true);
        var itemType = source.GetType("AlertItem", true);
        var accidentType = managerType.GetNestedType("Accident", BindingFlags.NonPublic);
        var go = new GameObject("TrafficAccidentsQA");
        var manager = go.AddComponent(managerType);
        if (managerType.GetProperty("Instance").GetValue(null) == null)
            managerType.GetMethod("Awake", InstanceFlags).Invoke(manager, null);
        var records = (IDictionary)managerType.GetField("accidents", InstanceFlags).GetValue(manager);
        object item = Activator.CreateInstance(itemType);
        itemType.GetField("id").SetValue(item, 17);
        itemType.GetField("status").SetValue(item, bit("STATUS_ACTIVE"));
        itemType.GetField("alert").SetValue(item, bit("ALERT_PATH_ACCIDENT"));
        var items = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType));
        items.Add(item);
        Action<int> apply = epoch => managerType.GetMethod("ApplyAlerts").Invoke(manager, new object[] { items, epoch });
        apply(1);
        check(records.Count == 1, "事故フラグ1件につき事故車の状態1件");
        object original = records[17];
        apply(1);
        check(ReferenceEquals(original, records[17]), "再取得で抽選を繰り返さない");
        managerType.GetMethod("RefreshPath").Invoke(manager, new object[] { 17 });
        check(ReferenceEquals(original, records[17]), "カメラ移動・道路再生成で外観を保持");
        apply(2);
        check(!ReferenceEquals(original, records[17]), "同じ道路の次エポックの事故は新しく抽選");

        var layoutType = source.GetType("RoadLaneLayout", true);
        var lineType = source.GetType("VehiclePolyline", true);
        object layout = Activator.CreateInstance(layoutType, new object[] { 10f, 1f, 0f, 0f, 2, bit("DIR_BOTH") });
        object line = Activator.CreateInstance(lineType, new object[] { new List<Vector3> { new Vector3(0, 20, 0), new Vector3(0, 25, 100) } });
        object accident = records[17];
        Action<string, object> set = (name, value) => accidentType.GetField(name).SetValue(accident, value);
        var bounds = new Bounds(new Vector3(0, .75f, 0), new Vector3(1.8f, 1.5f, 4.5f));
        set("Bounds", bounds); set("Progress", .5f); set("Lane", .5f); set("Forward", true); set("Yaw", 0f);
        var placement = managerType.GetMethod("TryPlacement", StaticFlags);
        var rolls = (float[])managerType.GetField("Rolls", StaticFlags).GetValue(null);
        check(Array.FindAll(rolls, r => r == 0f).Length == 3 && Array.IndexOf(rolls, 90f) >= 0
            && Array.IndexOf(rolls, 180f) >= 0 && rolls.Length == 5, "斜め停止・横転・転覆の抽選比率が3:1:1");
        set("Yaw", 45f);
        foreach (float roll in new[] { 0f, 90f, -90f, 180f })
        {
            set("Roll", roll);
            object[] args = { line, layout, bit("DIR_BOTH"), bit("TRAFFIC_HAND_LEFT"), accident, null, null, null };
            check((bool)placement.Invoke(null, args), "斜め停止・横転・転覆の配置が成立");
            var surface = (Vector3)args[5]; var position = (Vector3)args[6]; var rotation = (Quaternion)args[7];
            Vector3 tangent = new Vector3(0, 5, 100).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, tangent).normalized;
            Vector3 normal = Vector3.Cross(tangent, right).normalized;
            check(Mathf.Abs(Vector3.Dot(rotation * Vector3.up, normal) - Mathf.Cos(roll * Mathf.Deg2Rad)) < .001f,
                "車体の上下は道路に対して水平・垂直のいずれか");
            check(Mathf.Abs(Vector3.Angle(rotation * Vector3.forward, tangent) - 45f) < .01f, "広い道路では斜めの向きを保つ");
            float minimum = float.PositiveInfinity;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                var p = position + rotation * (bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z)));
                minimum = Mathf.Min(minimum, Vector3.Dot(p - surface, normal));
                check(Mathf.Abs(Vector3.Dot(p - surface, right)) <= 4.001f, "回転後も歩道にはみ出さない");
            }
            check(minimum >= -.001f && minimum < .2f, "高架・坂道で回転後の最下部が路面に接地");
        }
        object narrow = Activator.CreateInstance(layoutType, new object[] { 3f, 0f, 0f, 0f, 1, bit("DIR_BOTH") });
        object[] limited = { line, narrow, bit("DIR_BOTH"), bit("TRAFFIC_HAND_LEFT"), accident, null, null, null };
        check((bool)placement.Invoke(null, limited) && Vector3.Angle((Quaternion)limited[7] * Vector3.forward, new Vector3(0,5,100)) < 20,
            "狭路では車道幅の範囲で向きを戻す");
        set("Yaw", 0f);
        object[] backward = { line, layout, bit("DIR_BACKWARD"), bit("TRAFFIC_HAND_RIGHT"), accident, null, null, null };
        placement.Invoke(null, backward);
        check(Vector3.Dot((Quaternion)backward[7] * Vector3.forward, new Vector3(0, 5, 100).normalized) < -.99f, "逆方向の一方通行に向きを合わせる");
        object shortLine = Activator.CreateInstance(lineType, new object[] { new List<Vector3> { Vector3.zero, Vector3.forward } });
        object[] shortArgs = { shortLine, layout, bit("DIR_BOTH"), bit("TRAFFIC_HAND_LEFT"), accident, null, null, null };
        check(!(bool)placement.Invoke(null, shortArgs), "車体を収められない短い道路には置かない");

        var pathType = source.GetType("GeneratedModels.PathSummary", true);
        object path = Activator.CreateInstance(pathType);
        pathType.GetField("start_point").SetValue(path, new List<object> { 0f, 0f, 0f });
        pathType.GetField("end_point").SetValue(path, new List<object> { 0f, 0f, 100f });
        bool FireAllowed(float y) => (bool)managerType.GetMethod("FireAllowed", StaticFlags)
            .Invoke(null, new object[] { path, new Vector3(0, y, 50), null });
        check(FireAllowed(20), "高架道路では炎と煙を許可");
        check(!FireAllowed(-20), "相対高さ0でも地形下のトンネルでは炎と煙なし");
        pathType.GetField("start_point").SetValue(path, new List<object> { 0f, -10f, 0f });
        check(!FireAllowed(1), "地下道路の坑口側も炎と煙なし");

        var root = new GameObject("AccidentRootQA"); root.transform.SetParent(go.transform);
        set("Root", root);
        var car = new GameObject("Car");
        car.transform.SetParent(root.transform, false);
        car.transform.localRotation = Quaternion.Euler(0, 35, 90);
        root.transform.position = new Vector3(1, 3, 87);
        set("Car", car);
        var focus = managerType.GetMethod("TryGetVehicleCenter", InstanceFlags);
        object[] query = { 17, null };
        check(!(bool)focus.Invoke(manager, query), "未配置の事故車は注視しない");
        set("Ready", true);
        check((bool)focus.Invoke(manager, query) && (Vector3)query[1] == car.transform.TransformPoint(bounds.center),
            "横転した車体の中心を注視する");
        root.SetActive(false);
        var updateFire = managerType.GetMethod("UpdateFire", StaticFlags);
        var flipped = Quaternion.Euler(0, 0, 180);
        updateFire.Invoke(null, new object[] { accident, false, flipped });
        check(root.GetComponentsInChildren<ParticleSystem>(true).Length == 0, "地下の事故車には煙を生成しない");
        updateFire.Invoke(null, new object[] { accident, true, flipped });
        var fire = (GameObject)accidentType.GetField("Fire").GetValue(accident);
        check(Vector3.Dot(fire.transform.up, Vector3.up) > .999f && fire.transform.localPosition.z > 1
            && fire.transform.localPosition.y > -.1f, "転覆時も車体前方の上面から火と煙が昇る");
        var play = source.GetType("FireEffectFactory").GetMethod("PlayPlume");
        for (int i = 0; i < 2; i++)
        {
            root.SetActive(true);
            play.Invoke(null, new object[] { fire });
            var systems = fire.GetComponentsInChildren<ParticleSystem>();
            check(systems.Length == 2, "事故車には炎と煙が一組");
            foreach (var particles in systems)
            {
                check(particles.isPlaying, "表示と再表示で再生 " + particles.name);
                particles.Simulate(3f, true, true, false);
                var buffer = new ParticleSystem.Particle[particles.main.maxParticles];
                int count = particles.GetParticles(buffer);
                check(count > 0, "車サイズの粒子が発生 " + particles.name);
                float y = 0;
                for (int j = 0; j < count; j++) y += buffer[j].position.y;
                check(y > count * .2f, "上向きに昇る " + particles.name);
            }
            root.SetActive(false);
        }
        root.SetActive(true);
        updateFire.Invoke(null, new object[] { accident, true, flipped });
        check(ReferenceEquals(fire, accidentType.GetField("Fire").GetValue(accident)), "再配置で火と煙を再生成しない");
        updateFire.Invoke(null, new object[] { accident, false, flipped });
        check(!fire.activeSelf, "地下へ移った道路の火と煙を止める");

        itemType.GetField("alert").SetValue(item, 0);
        apply(2);
        check(records.Count == 0 && !root.activeSelf, "事故解消で車体と煙を撤去");
        itemType.GetField("alert").SetValue(item, bit("ALERT_PATH_ACCIDENT"));
        apply(2);
        managerType.GetMethod("ClearAll").Invoke(manager, null);
        check(records.Count == 0, "都市切り替えで抽選結果を破棄");
        UnityEngine.Object.DestroyImmediate(go);
    }
}
