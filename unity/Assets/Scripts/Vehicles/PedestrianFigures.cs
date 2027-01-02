using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Instanced drawing of every person the effects show: road pedestrians, people at stops, and crowds on building sites.
/// People are grouped into figure sets by what they look like. The ordinary set is Models/Props/pedestrian_{n}; a set named S
/// (people carrying something, children, humanoid robots and so on) is pedestrian_S_{n}. A set without models is drawn with the ordinary set, so a model may name a set
/// before its figures exist. Sets load on first use and are owned by one instance; set numbers are valid only within it.
/// People next to the camera, as when walking, are drawn with Models/Ground/person/{model name} where it exists: the same build and clothes in detail.
///
/// Effects outside PedestrianManager register as sources and add their figures when the frame is drawn.
/// This class also keeps how the visitors of each shown building look, which decides the sets of road pedestrians at its entrances.
/// </summary>
public sealed class PedestrianFigures
{
    public const string ORDINARY = "";
    public const int ORDINARY_SET = 0;
    private const int MAX_MODELS_PER_SET = 16;
    private const string MODEL_PREFIX = "pedestrian_";
    private const string NEAR_FOLDER = GroundModels.Root + "person/";
    private const float NEAR_DISTANCE = 15f;
    private const float STEP_HEIGHT = 1.7f;   // Body height (m) at which a person walks with StepLength.

    /// <summary>An effect that adds people to the frame being drawn.</summary>
    public interface ISource { void AddFigures(PedestrianFigures figures); }

    /// <summary>Share (0-1) of a building's visitors who look like a figure set. The rest are ordinary.</summary>
    public readonly struct Look
    {
        public readonly string Set;
        public readonly float Share;

        public Look(string set, float share)
        {
            Set = set;
            Share = share;
        }
    }

    private static readonly HashSet<ISource> sources = new HashSet<ISource>();
    private static readonly List<ISource> sourceList = new List<ISource>();
    private static readonly Dictionary<int, (Object owner, Look[] looks)> visitors = new Dictionary<int, (Object, Look[])>();

    public static bool HasSources => sources.Count > 0;
    public static void Register(ISource source) => sources.Add(source);
    public static void Unregister(ISource source) => sources.Remove(source);

    /// <summary>Record the looks of a building's visitors. owner is the object that holds them; a later owner replaces an earlier one.</summary>
    public static void SetVisitors(int building, Object owner, Look[] looks) => visitors[building] = (owner, looks);

    public static void ClearVisitors(int building, Object owner)
    {
        if (visitors.TryGetValue(building, out var entry) && entry.owner == owner) visitors.Remove(building);
    }

    /// <summary>Looks of a building's visitors, or null when they are all ordinary or the building is not shown in detail.</summary>
    public static Look[] Visitors(int building)
        => visitors.TryGetValue(building, out var entry) && entry.owner != null ? entry.looks : null;

    /// <summary>One figure as the Pedestrian shader reads it; the layout must match its PedestrianInstance.</summary>
    private struct Figure
    {
        public Vector4 positionScale;   // Foot position and uniform scale.
        public Vector4 headingGait;     // Heading x, heading z, gait phase in cycles, 1 while walking or 0 while standing.
    }

    private sealed class Model
    {
        public PropRenderModel source;   // Null for the box used without FBX assets.
        public string name;
        public float step = 1;           // Step length relative to StepLength. Follows body height so that a child's feet reach the ground.
        public Model near;               // Detailed version, looked up when someone first comes close.
        public bool nearResolved;
        public readonly List<PropRenderModel.Part> parts = new List<PropRenderModel.Part>();   // Materials use the Pedestrian shader and are owned here.
        public readonly List<Figure> figures = new List<Figure>();
        public GraphicsBuffer buffer;

        public void Dispose()
        {
            foreach (var part in parts) Object.Destroy(part.material);
            parts.Clear();
            source?.Dispose();
            buffer?.Dispose(); buffer = null;
        }
    }

    private static readonly int FiguresId = Shader.PropertyToID("_Pedestrians");
    private static readonly int StepLengthId = Shader.PropertyToID("_StepLength");
    private static readonly int PartLocalId = Shader.PropertyToID("_PartLocal");
    private static readonly int PartNormalId = Shader.PropertyToID("_PartNormal");

    private readonly List<Model> models = new List<Model>();
    private readonly List<List<Model>> sets = new List<List<Model>>();
    private readonly Dictionary<string, int> setIndex = new Dictionary<string, int>();
    private Shader shader;
    private MaterialPropertyBlock properties;
    private Vector3 low, high, eye;
    private bool nearModels;
    private bool any;

    /// <summary>Step length (m) of an adult of STEP_HEIGHT, which the gait phase is measured in. One gait cycle of the shader is two steps.</summary>
    public float StepLength { get; set; } = .65f;

    /// <summary>Load the ordinary set. False until ModelManager exists, when nothing can be drawn yet.</summary>
    public bool Prepare()
    {
        if (sets.Count > 0) return true;
        if (ModelManager.Instance == null) return false;
        if (shader == null) shader = Resources.Load<Shader>("Shaders/Pedestrian");
        var ordinary = Load(MODEL_PREFIX);
        if (ordinary.Count == 0) ordinary.Add(Box());
        sets.Add(ordinary);
        setIndex[ORDINARY] = ORDINARY_SET;
        return true;
    }

    /// <summary>Number of a figure set, loading its models on first use. A set without models answers the ordinary set.</summary>
    public int Resolve(string name)
    {
        if (string.IsNullOrEmpty(name) || !Prepare()) return ORDINARY_SET;
        if (setIndex.TryGetValue(name, out int index)) return index;
        var loaded = Load($"{MODEL_PREFIX}{name}_");
        index = loaded.Count == 0 ? ORDINARY_SET : sets.Count;
        if (loaded.Count > 0) sets.Add(loaded);
        setIndex[name] = index;
        return index;
    }

    /// <summary>Start a frame: forget the people queued for the previous one.</summary>
    public void Begin()
    {
        foreach (var model in models) model.figures.Clear();
        any = false;
        var camera = Camera.main;
        nearModels = camera != null && GraphicsConfig.DetailModels && GraphicsConfig.CloseModels;
        if (nearModels) eye = camera.transform.position;
    }

    /// <summary>Queue one person for this frame. The gait phase follows distance walked, so faster walkers step faster; a stopped figure stands upright.</summary>
    public void Add(int set, int variant, Vector3 position, Vector3 heading, float walked, bool moving, float scale)
    {
        if (sets.Count == 0) return;
        var models = sets[set >= 0 && set < sets.Count ? set : ORDINARY_SET];
        heading.y = 0;
        heading = heading.sqrMagnitude < .0001f ? Vector3.forward : heading.normalized;
        var model = models[Mathf.Abs(variant) % models.Count];
        float phase = StepLength > 0 ? Mathf.Repeat(walked / (StepLength * model.step * 2), 1) : 0;
        if (nearModels && (position - eye).sqrMagnitude < NEAR_DISTANCE * NEAR_DISTANCE) model = Near(model) ?? model;
        model.figures.Add(new Figure { positionScale = new Vector4(position.x, position.y, position.z, scale),
            headingGait = new Vector4(heading.x, heading.z, phase, moving ? 1 : 0) });
        if (!any) { low = high = position; any = true; }
        else { low = Vector3.Min(low, position); high = Vector3.Max(high, position); }
    }

    /// <summary>Let the registered sources add their people.</summary>
    public void AddFromSources()
    {
        sourceList.Clear();
        sourceList.AddRange(sources);
        foreach (var source in sourceList) source.AddFigures(this);
    }

    /// <summary>Draw the people queued since <see cref="Begin"/>.</summary>
    public void Draw()
    {
        if (!any) return;
        var bounds = new Bounds((low + high) * .5f, high - low + new Vector3(4, 4, 4));
        properties ??= new MaterialPropertyBlock();
        foreach (var model in models)
        {
            int count = model.figures.Count;
            if (count == 0) continue;
            if (model.buffer == null || model.buffer.count < count)
            {
                model.buffer?.Dispose();
                model.buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Mathf.NextPowerOfTwo(Mathf.Max(64, count)), 32);
            }
            model.buffer.SetData(model.figures);
            properties.SetBuffer(FiguresId, model.buffer);
            properties.SetFloat(StepLengthId, StepLength * model.step);
            foreach (var part in model.parts)
            {
                properties.SetMatrix(PartLocalId, part.local);
                properties.SetMatrix(PartNormalId, part.local.inverse.transpose);
                var rp = new RenderParams(part.material) { worldBounds = bounds, matProps = properties,
                    shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
                Graphics.RenderMeshPrimitives(rp, part.mesh, part.submesh, count);
            }
        }
    }

    public void Dispose()
    {
        foreach (var model in models) model.Dispose();
        models.Clear();
        sets.Clear();
        setIndex.Clear();
        any = false;
    }

    /// <summary>
    /// Models named prefix{n} from 0 upward. The Pedestrian shader moves the limbs from joint data in the models' UV channels;
    /// a model without it glides in its authored pose.
    /// </summary>
    private List<Model> Load(string prefix)
    {
        var loaded = new List<Model>();
        for (int i = 0; i < MAX_MODELS_PER_SET; i++)
        {
            string name = $"{prefix}{i}";
            if (ModelManager.Instance.GetModel($"Models/Props/{name}", true) == null) break;
            var source = new PropRenderModel(name);
            if (source.normal.Count == 0) { source.Dispose(); break; }
            var model = new Model { source = source, name = name };
            float height = 0;
            foreach (var part in source.normal)
            {
                height = Mathf.Max(height, Utils.TransformBounds(part.mesh.bounds, part.local).max.y);
                var color = part.material.HasProperty("_BaseColor") ? part.material.GetColor("_BaseColor") : part.material.color;
                model.parts.Add(new PropRenderModel.Part { mesh = part.mesh, submesh = part.submesh, local = part.local,
                    material = FigureMaterial(part.material.name, color,
                        part.material.HasProperty("_Smoothness") ? part.material.GetFloat("_Smoothness") : .15f,
                        part.material.HasProperty("_Metallic") ? part.material.GetFloat("_Metallic") : 0f) });
            }
            model.step = height / STEP_HEIGHT;
            loaded.Add(model);
            models.Add(model);
        }
        return loaded;
    }

    private Model Near(Model model)
    {
        if (model.nearResolved) return model.near;
        model.nearResolved = true;
        var prefab = model.name != null ? ModelManager.Instance.GetModel(NEAR_FOLDER + model.name, true) : null;
        var filter = prefab != null ? prefab.GetComponentInChildren<MeshFilter>(true) : null;
        if (filter == null) return null;
        var source = filter.GetComponent<MeshRenderer>().sharedMaterial;
        var material = FigureMaterial(source.name, source.GetColor("_BaseColor"), source.GetFloat("_Smoothness"), source.GetFloat("_Metallic"));
        material.SetTexture("_BaseMap", source.GetTexture("_BaseMap"));
        material.SetTexture("_BumpMap", source.GetTexture("_BumpMap"));
        model.near = new Model { step = model.step };
        model.near.parts.Add(new PropRenderModel.Part { mesh = filter.sharedMesh, submesh = 0, material = material,
            local = prefab.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix });
        models.Add(model.near);
        return model.near;
    }

    /// <summary>Humanoid box drawn when no models exist, so the effects work without FBX assets.</summary>
    private Model Box()
    {
        var box = new Model();
        box.parts.Add(new PropRenderModel.Part { mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx"), submesh = 0,
            material = FigureMaterial("PedestrianBoxMaterial", new Color(.85f, .75f, .6f), .15f, 0f),
            local = Matrix4x4.TRS(new Vector3(0, .85f, 0), Quaternion.identity, new Vector3(.4f, 1.7f, .3f)) });
        models.Add(box);
        return box;
    }

    private Material FigureMaterial(string name, Color color, float smoothness, float metallic)
    {
        var material = new Material(shader) { name = name };
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", metallic);
        return material;
    }
}
