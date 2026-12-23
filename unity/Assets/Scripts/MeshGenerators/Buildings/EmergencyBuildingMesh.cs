using System.Collections.Generic;
using UnityEngine;
using Body = OpenSpaceLayout.EmergencyBody;

/// <summary>
/// 本棟だけを区画の輪郭と階数から作る。外観ごとの site_main はガラス・外装・銘板の材質の参照元。
/// 車庫や車両は実寸を保ち、本棟と同じ配置計画で描く。
/// </summary>
internal sealed class EmergencyBuildingMesh
{
    readonly Body body;
    readonly BuildingMeshParts target;
    readonly float ground, level;
    readonly bool close, far, fire, police, alt;
    readonly Material wall, glass, frame, stone, panel, window, brick, roof, label, copper, accent;
    readonly System.Action<Vector3, Vector2, Vector3> plant;

    public static void Append(Body body, GameObject sample, DrawLod lod, float elevation, BuildingMeshParts target,
        System.Action<Vector3, Vector2, Vector3> plant = null)
    {
        var materials = BuildingMeshUtils.GetModuleMaterials(sample);
        if (materials == null || materials.Length == 0) return;
        new EmergencyBuildingMesh(body, materials, lod, elevation, target, plant).Build();
    }

    EmergencyBuildingMesh(Body body, Material[] materials, DrawLod lod, float elevation, BuildingMeshParts target,
        System.Action<Vector3, Vector2, Vector3> plant)
    {
        this.body = body;
        this.target = target;
        ground = elevation;
        level = body.FloorHeight;
        fire = body.Variant == Constants.VARIANT_FIRE_STATION;
        police = body.Variant == Constants.VARIANT_POLICE_STATION;
        alt = body.Alternate;
        close = lod == DrawLod.Close;
        far = lod == DrawLod.Far;
        Material Find(string name, Material fallback = null)
        {
            foreach (var mat in materials)
                if (mat != null && mat.name == name) return mat;
            return fallback;
        }
        frame = Find("BD_DARK_METAL", materials[0]);
        stone = Find("BD_STONE", Find("MAT_LIMESTONE_CREAM", frame));
        panel = Find("BD_METAL_PANEL", stone);
        glass = Find("MAT_GLASS_CURTAIN", Find("BD_WINDOW", frame));
        window = Find("MAT_WINDOW_CIVIC", glass);
        brick = Find("MAT_BRICK_RUSSET", stone);
        roof = Find("MAT_ZINC_ROOF", stone);
        copper = Find("MAT_COPPER_PATINA", roof);
        label = Find("BD_LABEL_ATLAS");
        // 本棟の外観と表示距離で植え込みの有無を決め、葉は敷地と同じ株を使う。
        this.plant = Find("MAT_SHRUB_GREEN") != null ? plant : null;
        accent = Find("BD_FALU_RED", frame);
        wall = fire ? (alt ? Find("BD_CONCRETE", stone) : brick)
            : alt ? (police ? frame : Find("BD_CREAM_TILE", stone)) : Find("MAT_LIMESTONE_CREAM", stone);
    }

    static Vector2 Out(Vector2 along) => new Vector2(along.y, -along.x);
    Vector3 At(Vector2 p, float y) => new Vector3(p.x, ground + y, p.y);

    // 水平輪郭は XZ で反時計回り。外から見た左下、右下、右上、左上の順に頂点を渡す。
    void Quad(Material mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Rect uv)
    {
        int first = target.vertices.Count;
        target.vertices.Add(a); target.vertices.Add(b); target.vertices.Add(c); target.vertices.Add(d);
        target.uvs.Add(uv.min); target.uvs.Add(new Vector2(uv.xMax,uv.yMin));
        target.uvs.Add(uv.max); target.uvs.Add(new Vector2(uv.xMin,uv.yMax));
        var t = target.TrianglesFor(mat);
        t.Add(first); t.Add(first+2); t.Add(first+1);
        t.Add(first); t.Add(first+3); t.Add(first+2);
    }

    void Face(Material mat, Vector2 a, Vector2 b, float low, float high, Rect? uv = null)
    {
        Quad(mat, At(a,low), At(b,low), At(b,high), At(a,high),
            uv ?? new Rect(0, low * .5f, Vector2.Distance(a,b) * .5f, (high-low) * .5f));
    }

    void Box(Material mat, Vector2 center, Vector2 along, float width, float depth, float low, float high, bool soffit = false)
    {
        var x = along * (width * .5f);
        var z = Out(along) * (depth * .5f);
        Vector2 a = center-x+z, b = center+x+z, c = center+x-z, d = center-x-z;
        Face(mat,a,b,low,high); Face(mat,b,c,low,high); Face(mat,c,d,low,high); Face(mat,d,a,low,high);
        var uv = new Rect(0,0,width*.5f,depth*.5f);
        Quad(mat,At(a,high),At(b,high),At(c,high),At(d,high),uv);
        if (soffit) Quad(mat,At(d,low),At(c,low),At(b,low),At(a,low),uv);
    }

    void Deck(Vector2[] ring, float y, Material mat)
    {
        OpenSpaceBuildingMeshBuilder.Triangulate(new OpenSpaceLayout.Surface { Polygon = ring }, out var pts, out var indices);
        int start = target.vertices.Count;
        foreach (var p in pts)
        {
            target.vertices.Add(At(p,y));
            target.uvs.Add(p * .5f);
        }
        var t = target.TrianglesFor(mat);
        for (int i=0; i<indices.Count; i+=3)
        {
            t.Add(start + indices[i]);
            t.Add(start + indices[i+2]);
            t.Add(start + indices[i+1]);
        }
    }

    void Build()
    {
        var lower = body.GroundFloor;
        var upper = body.Upper;
        float top = level * body.Floors;
        if (lower != upper)
        {
            Facade(lower, 0, 1);
            Deck(lower, level, stone);
            Rim(lower, level, .34f);
            if (!far && body.GardenSize.x > 0) Garden();
            Facade(upper, 1, body.Floors);
        }
        else Facade(lower, 0, body.Floors);
        Deck(upper, top, stone);
        Roof(upper, top);
        Entrance();
    }

    void Garden()
    {
        var p = body.GardenCenter;
        var n = body.Forward;
        var axis = new Vector2(-n.y, n.x);
        float w = body.GardenSize.x, d = body.GardenSize.y;
        float bed = Mathf.Min(2.8f, w*.23f);
        foreach (int side in new[]{ -1, 1 })
        {
            var c = p + axis * (side * (w*.5f - bed*.5f - .32f));
            Box(wall,c,axis,bed,d-.75f,level,level+.42f);
            plant?.Invoke(At(c, level+.42f), axis, new Vector3(bed-.16f, .49f, d-.91f));
            if (close && w>8)
                Box(panel,c-axis*(side*(bed*.5f+.19f)),axis,.37f,d*.53f,level+.3f,level+.42f,true);
        }
        var edge = p + n*(d*.5f);
        Box(frame,edge,axis,w,.065f,level+1.04f,level+1.12f);
        int count = Mathf.CeilToInt(w/1.3f);
        for (int i=0; i<=count; i++)
            Box(frame,edge+axis*((float)i/count-.5f)*w,axis,.056f,.056f,level,level+1.06f);
    }

    void Rim(Vector2[] ring, float y, float height)
    {
        if (far) return;
        for (int i=0; i<ring.Length; i++)
        {
            var a = ring[i];
            var b = ring[(i+1)%ring.Length];
            float length = (b-a).magnitude;
            if (length < .05f) continue;
            Box(stone, (a+b)*.5f, (b-a)/length, length+.04f, .16f, y, y+height);
        }
    }

    void Facade(Vector2[] ring, int start, int end)
    {
        for (int i=0; i<ring.Length; i++)
        {
            Vector2 a = ring[i], b = ring[(i+1)%ring.Length];
            float length = Vector2.Distance(a,b);
            if (length < .001f) continue;
            Vector2 dir = (b-a)/length, n = Out(dir);
            bool front = Vector2.Dot(n,body.Forward) > .92f;
            float bottom = start * level, top = end * level;
            int count = Mathf.Max(1, Mathf.RoundToInt(length / (fire && !alt ? 2.85f : 1.56f)));
            // 遠景では棟の輪郭を残し、ガラスの画像を窓割りと階数に合わせて繰り返す。
            if (far)
            {
                Face(fire && !alt ? brick : glass, a,b,bottom,top,
                    fire && !alt ? (Rect?)null : new Rect(0,0,count/16f,(end-start)/8f));
                Face(wall,a+n*.025f,b+n*.025f,top-.56f,top);
                continue;
            }
            for (int k=start; k<end; k++)
            {
                float y = k*level;
                if (fire && !alt)
                {
                    Face(wall,a,b,y,y+level);
                    if (length < 1.85f) continue;
                    float bay = length/count;
                    for (int j=0; j<count; j++)
                    {
                        float w = Mathf.Min(1.83f,bay*.68f);
                        var c = a + dir * ((j+.5f)*bay) + n*.038f;
                        Face(window,c-dir*w*.5f,c+dir*w*.5f,y+.22f*level,y+.82f*level,
                            new Rect(((j+3*k+i)%4)*.25f,0,.25f,.5f));
                        if (close && (front || end<=4))
                            Box(stone,c,dir,w+.2f,.27f,y+.22f*level-.13f,y+.22f*level);
                    }
                    continue;
                }
                float sill = y + level*(k==0 ? .14f : body.Hospital ? .33f : .24f);
                float head = y + level*.89f;
                Face(wall,a,b,y,sill);
                Face(glass,a,b,sill,head,new Rect((i%16)/16f,(k%8)/8f,count/16f,.125f));
                Face(wall,a,b,head,y+level);
                if (close && length > 1.4f)
                {
                    var trim = body.Hospital && !alt ? stone : frame;
                    Box(trim,(a+b)*.5f,dir,length,.28f,sill-.11f,sill);
                    if (alt && front && k>0) Box(panel,(a+b)*.5f+n*.15f,dir,length,.52f,head,head+.09f,true);
                }
            }
            if (fire && !alt)
            {
                if (start == 0) Face(stone,a+n*.03f,b+n*.03f,0,.61f);
                Box(stone,(a+b)*.5f,dir,length,.38f,top-.26f,top);
                continue;
            }
            // 竪枠は階をまたいで通す。角が短い弧になる病棟には太い柱を立てない。
            bool pier = police || (alt && front);
            if (length < .9f || (!pier && !close)) continue;
            int step = pier ? 2 : 1;
            float thickness = pier ? (alt ? .15f : .28f) : .058f;
            float depth = pier ? .42f : .09f;
            var trimMat = pier ? (police && !alt ? wall : stone) : frame;
            for (int j=0; j<count; j+=step)
            {
                var p = a + dir*(j*length/count) + n*(depth*.41f);
                if (start==0 && Vector2.Distance(p,body.Entrance)<2.8f) continue;
                Box(trimMat,p,dir,thickness,depth,bottom,top);
            }
            if (front && start>0 && length>7 && Vector2.Dot((a+b)*.5f-body.Entrance,body.Forward)>-6)
                Core(a,b,dir,n,bottom,top);
        }
    }

    void Core(Vector2 a, Vector2 b, Vector2 dir, Vector2 n, float bottom, float top)
    {
        if (body.Hospital && alt)
        {
            foreach (float u in new[]{ .04f,.96f })
                Box(brick,Vector2.Lerp(a,b,u)+n*.21f,dir,.41f,.55f,bottom,top+.35f);
            return;
        }
        if (police && !alt) return;
        float width = Mathf.Min(3.45f,Vector2.Distance(a,b)*.24f);
        var center = Vector2.Lerp(a,b,police ? .83f : .19f);
        var finish = police ? brick : stone;
        Box(finish,center,dir,width,1.34f,bottom,top+1.32f);
        Box(frame,center,dir,width+.16f,1.48f,top+1.32f,top+1.44f);
        var p = center+n*.69f-dir*(width*.18f);
        for (int i=1; i<body.Floors; i++)
            Face(window,p-dir*.4f,p+dir*.4f,(i+.21f)*level,(i+.84f)*level,new Rect(i%4*.25f,.5f,.25f,.5f));
        if (close && body.Hospital)
            for (int i=0; i<4; i++) Box(panel,center+dir*(.21f+i*.24f)+n*.75f,dir,.09f,.22f,bottom,top+1.1f);
    }

    void Entrance()
    {
        if (far || body.EntranceWidth < 3) return;
        Vector2 n = body.Forward, dir = new Vector2(-n.y,n.x), p = body.Entrance;
        float w = Mathf.Min(body.EntranceWidth*.82f, body.Hospital ? 8 : 6);
        float door = Mathf.Min(w*.8f,4.56f), depth = body.CanopyDepth;
        float y = level*.77f;
        Box(frame,p+n*.22f,dir,door,.52f,0,y);
        for (int i=0; i<4; i++)
        {
            Vector2 a = p+n*.492f+dir*(door*(i*.25f-.5f)+.036f);
            Face(glass,a,a+dir*(door*.25f-.072f),.09f,y-.27f,new Rect(.32f,.02f,.045f,.09f));
            if (close) Face(panel,a+n*.018f,a+n*.018f+dir*(door*.25f-.072f),1.06f,1.11f);
        }
        Box(frame,p+n*(depth*.5f),dir,w,depth,y,y+.2f,true);
        Box(fire ? accent : panel,p+n*(depth*.5f),dir,w+.08f,depth+.07f,y+.2f,y+.32f);
        if (label != null)
        {
            // 銘板は BD_LABEL_ATLAS の 2 列 × 16 段。升目の縁の 2px は隣の色を拾わないために除く。
            int slot = police ? 1 : fire ? (alt ? 15 : 19) : 14;
            float span = Mathf.Min(2.18f,w*.77f);
            Vector2 q = p+n*(depth+.045f);
            Face(label,q-dir*(span*.5f),q+dir*(span*.5f),y+.22f-span*.25f,y+.22f,
                new Rect(slot%2*.5f+2/1024f,1-(slot/2+1)/16f+2/2048f,508/1024f,124/2048f));
        }
        foreach (int s in new[]{-1,1})
        {
            if (depth>1.2f) Box(frame,p+dir*(s*w*.43f)+n*(depth-.36f),dir,.14f,.14f,0,y);
            if (body.EntranceWidth < w+5 || plant == null) continue;
            var bed = p + dir*(s*(w*.5f+1.29f)) + n*.91f;
            Box(stone,bed,dir,2.12f,.73f,0,.34f);
            plant(At(bed, .34f), dir, new Vector3(1.94f, .45f, .61f));
        }
    }

    void Roof(Vector2[] ring, float top)
    {
        Vector2 at = body.Position, n = body.Forward, axis = new Vector2(-n.y,n.x);
        float r = body.RoofClearance;
        if (fire && !alt)
        {
            // 寄棟の斜面は外周と内側の水平な屋根の間だけに張り、凹地の切り欠きを跨がない。
            if (body.Ridge != null)
            {
                var slope = new OpenSpaceLayout.Surface { Polygon = ring, Holes = new[]{ body.Ridge } };
                OpenSpaceBuildingMeshBuilder.Triangulate(slope,out var points,out var indices);
                var inner = new HashSet<Vector2>(body.Ridge);
                var t = target.TrianglesFor(roof);
                for (int i=0; i<indices.Count; i+=3)
                {
                    for (int k=2; k>=0; k--)
                    {
                        var p = points[indices[i+k]];
                        t.Add(target.vertices.Count);
                        target.vertices.Add(At(p,top+(inner.Contains(p) ? body.Rise : 0)));
                        target.uvs.Add(p*.5f);
                    }
                }
                Deck(body.Ridge,top+body.Rise,roof);
            }
            if (body.TowerWidth > 0)
            {
                float w = body.TowerWidth;
                var p = body.TowerCenter;
                float cap = top+body.Rise+1.5f;
                Box(brick,p,axis,w,w,0,cap);
                Box(stone,p,axis,w+.26f,w+.26f,cap-.27f,cap);
                if (!far)
                    for (int i=0; i<body.Floors; i++)
                        for (int j=-1; j<=1; j++)
                        {
                            var c = p+n*(w*.5f+.017f)+axis*(j*w*.27f);
                            Face(window,c-axis*(w*.08f),c+axis*(w*.08f),(i+.21f)*level,(i+.85f)*level,new Rect(.25f,0,.25f,.5f));
                        }
                Hip(p,axis,w+.53f,cap);
            }
            return;
        }
        Rim(ring,top,.38f);
        if (!far && body.Equipment != null)
            foreach (var p in body.Equipment)
            {
                Box(frame,p,axis,5.52f,2.38f,top,top+.18f);
                for (int i=-1; i<=1; i++)
                {
                    var machine = p + axis*(i*1.77f);
                    Box(panel,machine,axis,1.65f,2.17f,top+.18f,top+1.27f);
                    Box(frame,machine,axis,1.28f,1.76f,top+1.27f,top+1.31f);
                    if (close)
                        for (int j=-2; j<=2; j++)
                            Box(stone,machine+n*(j*.31f),axis,1.23f,.10f,top+1.31f,top+1.36f);
                }
                if (close)
                    Box(panel,p-n*1.5f,axis,6.12f,.34f,top+.24f,top+.47f,true);
            }
        if (r < 1.4f) return;
        float width = Mathf.Min(r*1.37f,7);
        if (fire)
        {
            int count = Mathf.Clamp((int)(r*.51f),1,5);
            float step = Mathf.Min(3.3f,r*1.19f/count);
            for (int i=0; i<count; i++)
            {
                var a = at+n*(step*(count*.5f-i))-axis*(width*.5f);
                var b = a+axis*width;
                var c = b-n*step;
                var d = a-n*step;
                Quad(roof,At(a,top),At(b,top),At(c,top+1.28f),At(d,top+1.28f),new Rect(0,0,width*.5f,step*.5f));
                Face(glass,c,d,top,top+1.28f,new Rect(0,0,.375f,.125f));
                Triangle(frame,At(a,top),At(d,top),At(d,top+1.28f));
                Triangle(frame,At(c,top),At(b,top),At(c,top+1.28f));
            }
            return;
        }
        float depth = Mathf.Min(3.7f,r*.89f);
        Box(stone,at,axis,width,depth,top,top+1.75f);
        Box(frame,at,axis,width+.17f,depth+.17f,top+1.75f,top+1.89f);
        if (!far)
        {
            var grille = at+n*(depth*.5f+.025f);
            Face(frame,grille-axis*(width*.4f),grille+axis*(width*.4f),top+.39f,top+1.46f);
            if (close)
                for(int i=0; i<7; i++)
                    Box(panel,grille+n*.05f,axis,width*.79f,.12f,top+.42f+i*.148f,top+.47f+i*.148f);
        }
        if (police)
        {
            float z = top+1.89f;
            Box(stone,at,axis,1,1,z,z+.61f);
            Box(frame,at,axis,.13f,.13f,z+.61f,z+5.46f);
            if (!far)
            {
                Box(panel,at,axis,1.77f,.1f,z+3.4f,z+3.51f);
                foreach (int side in new[]{-1,1})
                {
                    Box(panel,at+axis*(side*.8f),axis,.11f,.11f,z+2.9f,z+4.36f);
                    var foot = at+axis*(side*.47f);
                    Quad(frame,At(foot,z+.61f),At(foot+axis*.08f,z+.61f),At(at+axis*.08f,z+3.42f),At(at,z+3.42f),new Rect(0,0,1,1));
                }
            }
        }
        else if (!far)
        {
            for (int i=0; i<Mathf.FloorToInt(width/1.45f); i++)
            {
                var fan = at+axis*((i+.5f)*1.45f-width*.5f);
                Box(panel,fan,axis,1.28f,1.18f,top+1.89f,top+2.04f);
                for (int k=0; k<10; k++)
                {
                    Vector2 Ray(int j) => fan + new Vector2(Mathf.Cos(j*Mathf.PI*.2f),Mathf.Sin(j*Mathf.PI*.2f))*.47f;
                    Triangle(frame,At(fan,top+2.06f),At(Ray(k+1),top+2.06f),At(Ray(k),top+2.06f));
                }
            }
        }
    }

    void Hip(Vector2 p, Vector2 axis, float width, float y)
    {
        var a = axis*(width*.5f);
        var b = Out(a);
        var edge = new[]{p-a+b,p+a+b,p+a-b,p-a-b};
        for(int i=0; i<4; i++) Triangle(copper,At(edge[i],y),At(p,y+width*.47f),At(edge[(i+1)%4],y));
    }

    void Triangle(Material mat, Vector3 a, Vector3 b, Vector3 c)
    {
        var t = target.TrianglesFor(mat);
        int first = target.vertices.Count;
        target.vertices.Add(a); target.vertices.Add(b); target.vertices.Add(c);
        target.uvs.Add(Vector2.zero); target.uvs.Add(new Vector2(.5f,1)); target.uvs.Add(Vector2.right);
        t.Add(first); t.Add(first+1); t.Add(first+2);
    }
}
