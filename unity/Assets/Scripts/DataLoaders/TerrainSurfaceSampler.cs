using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Build resident terrain tiles locally from the core's base grid (/terrain/near) and edited cells (/terrain/dynamic),
/// using the same rule as the core's TerrainSurface: bicubic-interpolate the base grid onto the edited-cell node grid,
/// overwrite nodes inside edited cells, then bilinearly sample the tile points. Tiles therefore need no request,
/// so the camera can move anywhere (including while an epoch runs) without asking the core.
/// Keep this rule identical to genesis-core TerrainSurface; any difference shows as seams and grounding mismatches.
/// Immutable snapshot: an update creates a new instance, so background tile generation can read it without locks.
/// Coordinates are map-local (origin at the map's lower-left corner) and cells are backend cells.
/// </summary>
public sealed class TerrainSurfaceSampler
{
    private readonly float[] near;            // Base grid rows (z) × cols (x), never changed during a session.
    private readonly int nearRows, nearCols;
    private readonly double nearSpacing, dynamicSpacing, cellSize, mapWidth, mapHeight;
    private readonly int cellsX, cellsY;
    private readonly Dictionary<Vector2Int, float[]> editedCells;   // Edited backend cell → node grid (rows × cols of cellSize/dynamicSpacing+1).
    private readonly int editedSize;
    private readonly Dictionary<Vector2Int, int> versions;           // Unity cell → /terrain/cell-versions revision this snapshot reflects.
    private readonly Dictionary<Vector2Int, int> editVersions;       // Edited backend cell → 節点格子を受け取ったときの edit_version。

    public TerrainSurfaceSampler(float[] near, int nearRows, int nearCols, TerrainSettingsData settings,
        Dictionary<Vector2Int, float[]> editedCells, Dictionary<Vector2Int, int> editVersions, Dictionary<Vector2Int, int> versions)
    {
        this.near = near;
        this.nearRows = nearRows;
        this.nearCols = nearCols;
        nearSpacing = settings.near_map_spacing;
        dynamicSpacing = settings.dynamic_map_spacing;
        cellSize = settings.cell_size;
        mapWidth = settings.map_width;
        mapHeight = settings.map_height;
        cellsX = settings.map_width / settings.cell_size;
        cellsY = settings.map_height / settings.cell_size;
        editedSize = settings.cell_size / settings.dynamic_map_spacing + 1;
        this.editedCells = editedCells;
        this.editVersions = editVersions;
        this.versions = versions;
    }

    public Dictionary<Vector2Int, float[]> EditedCells => editedCells;
    /// <summary>書き換えたセルの節点格子を受け取ったときの edit_version(/terrain/dynamic/changes の since に渡す)。</summary>
    public int EditVersion(Vector2Int backendCell) => editVersions.TryGetValue(backendCell, out int version) ? version : 0;
    public int EditedCellSize => editedSize;
    public int Version(Vector2Int unityCell) => versions.TryGetValue(unityCell, out int version) ? version : 0;

    /// <summary>Elevations of one backend cell on a resolution×resolution grid sharing its borders with neighbors, as [z, x]. Thread-safe.</summary>
    public void Tile(Vector2Int backendCell, int resolution, float[,] output)
    {
        var xs = Linspace(backendCell.x * cellSize, (backendCell.x + 1) * cellSize, resolution);
        var zs = Linspace(backendCell.y * cellSize, (backendCell.y + 1) * cellSize, resolution);
        Sample(xs, zs, output);
    }

    /// <summary>Tile と同じ格子のうち、列 col0・行 row0 から output の大きさぶんだけを求める。値は Tile の同じ位置と一致する。</summary>
    public void TilePatch(Vector2Int backendCell, int resolution, int col0, int row0, float[,] output)
    {
        var xs = new double[output.GetLength(1)];
        var zs = new double[output.GetLength(0)];
        Array.Copy(Linspace(backendCell.x * cellSize, (backendCell.x + 1) * cellSize, resolution), col0, xs, 0, xs.Length);
        Array.Copy(Linspace(backendCell.y * cellSize, (backendCell.y + 1) * cellSize, resolution), row0, zs, 0, zs.Length);
        Sample(xs, zs, output);
    }

    /// <summary>升(高さが変わったかを見る単位)の一辺の節点間隔の数。</summary>
    public const int BlockNodes = 10;

    /// <summary>一辺 nodeSize 節点のセルを升に分けたときの、一辺の升の数。</summary>
    public static int BlocksPerSide(int nodeSize) => (nodeSize - 1 + BlockNodes - 1) / BlockNodes;

    /// <summary>
    /// 書き換えたセルの節点格子(行 z × 列 x、一辺 size)の、升ごとの高さの内容のハッシュ(行 z × 列 x)。
    /// 升は境界の節点を隣と共有するので、境界の節点が変わると、その節点から面を張る両側の升が変わる。
    /// </summary>
    public static uint[] BlockHashes(float[] nodes, int size)
    {
        int count = BlocksPerSide(size);
        var hashes = new uint[count * count];
        for (int bz = 0; bz < count; bz++)
        {
            int z1 = Math.Min((bz + 1) * BlockNodes, size - 1);
            for (int bx = 0; bx < count; bx++)
            {
                int x1 = Math.Min((bx + 1) * BlockNodes, size - 1);
                uint hash = 2166136261u;
                for (int z = bz * BlockNodes; z <= z1; z++)
                {
                    int row = z * size;
                    for (int x = bx * BlockNodes; x <= x1; x++)
                        hash = (hash ^ (uint)BitConverter.SingleToInt32Bits(nodes[row + x])) * 16777619u;
                }
                hashes[bz * count + bx] = hash;
            }
        }
        return hashes;
    }

    /// <summary>
    /// /terrain/dynamic/changes の応答を節点格子 nodes(一辺 size)へ書き込む。応答は範囲の列で、範囲は列・行・幅・高さの int32 と、
    /// 行優先に並んだ float32 の標高。形式が合わなければ false(nodes は途中まで書き換わっているので捨てる)。
    /// </summary>
    public static bool ApplyChanges(byte[] body, float[] nodes, int size)
    {
        int offset = 0;
        while (offset < body.Length)
        {
            if (body.Length - offset < 4 * sizeof(int)) return false;
            int column = BitConverter.ToInt32(body, offset), row = BitConverter.ToInt32(body, offset + 4);
            int width = BitConverter.ToInt32(body, offset + 8), height = BitConverter.ToInt32(body, offset + 12);
            offset += 4 * sizeof(int);
            if (column < 0 || row < 0 || width <= 0 || height <= 0 || column > size - width || row > size - height
                || (long)width * height * sizeof(float) > body.Length - offset) return false;
            for (int r = 0; r < height; r++)
                Buffer.BlockCopy(body, offset + r * width * sizeof(float), nodes, ((row + r) * size + column) * sizeof(float), width * sizeof(float));
            offset += width * height * sizeof(float);
        }
        return true;
    }

    /// <summary>
    /// 升のハッシュが before から after へ変わったとき、高さの変わりうるタイルの格子点の範囲(x が列、y が行)。
    /// 変わった升を長方形にまとめ、升の節点から面を張る格子点(升の両端から節点の間隔ぶん外まで)に広げる。
    /// nodes はセルの一辺の節点の間隔の数、resolution はタイルの一辺の格子点の数。
    /// </summary>
    public static List<RectInt> ChangedTileRanges(uint[] before, uint[] after, int nodes, int resolution)
    {
        int count = BlocksPerSide(nodes + 1);
        double scale = (resolution - 1) / (double)nodes;
        var changed = new bool[after.Length];
        for (int i = 0; i < after.Length; i++) changed[i] = before[i] != after[i];
        var ranges = new List<RectInt>();
        for (int z = 0; z < count; z++)
            for (int x = 0; x < count; x++)
            {
                if (!changed[z * count + x]) continue;
                // 変わった升を、右へ、次に下へ伸ばした長方形にまとめる。
                int x1 = x, z1 = z;
                while (x1 + 1 < count && changed[z * count + x1 + 1]) x1++;
                bool grows = true;
                while (grows && z1 + 1 < count)
                {
                    for (int i = x; i <= x1 && grows; i++) grows = changed[(z1 + 1) * count + i];
                    if (grows) z1++;
                }
                for (int j = z; j <= z1; j++) for (int i = x; i <= x1; i++) changed[j * count + i] = false;
                int col0 = Math.Max(0, (int)Math.Ceiling((x * BlockNodes - 1) * scale));
                int row0 = Math.Max(0, (int)Math.Ceiling((z * BlockNodes - 1) * scale));
                int col1 = Math.Min(resolution - 1, (int)Math.Floor((Math.Min((x1 + 1) * BlockNodes, nodes) + 1) * scale));
                int row1 = Math.Min(resolution - 1, (int)Math.Floor((Math.Min((z1 + 1) * BlockNodes, nodes) + 1) * scale));
                ranges.Add(new RectInt(col0, row0, col1 - col0 + 1, row1 - row0 + 1));
            }
        return ranges;
    }

    private static double[] Linspace(double start, double stop, int count)
    {
        var values = new double[count];
        double step = (stop - start) / (count - 1);
        for (int i = 0; i < count; i++) values[i] = start + i * step;
        values[count - 1] = stop;
        return values;
    }

    private void Sample(double[] xs, double[] zs, float[,] output)
    {
        int[] ix = new int[xs.Length], iz = new int[zs.Length];
        double[] fx = new double[xs.Length], fz = new double[zs.Length];
        for (int i = 0; i < xs.Length; i++) { double g = xs[i] / dynamicSpacing; ix[i] = (int)Math.Floor(g); fx[i] = g - ix[i]; }
        for (int i = 0; i < zs.Length; i++) { double g = zs[i] / dynamicSpacing; iz[i] = (int)Math.Floor(g); fz[i] = g - iz[i]; }
        int x0 = ix[0], z0 = iz[0];
        int nodeCols = ix[ix.Length - 1] - x0 + 2, nodeRows = iz[iz.Length - 1] - z0 + 2;
        var nx = new double[nodeCols];
        var nz = new double[nodeRows];
        for (int i = 0; i < nodeCols; i++) nx[i] = Math.Min((x0 + i) * dynamicSpacing, mapWidth);
        for (int i = 0; i < nodeRows; i++) nz[i] = Math.Min((z0 + i) * dynamicSpacing, mapHeight);
        float[,] nodes = BaseNodes(nx, nz);
        ApplyEdits(nx, nz, nodes);
        for (int r = 0; r < zs.Length; r++)
        {
            int row = iz[r] - z0;
            double wz0 = 1 - fz[r], wz1 = fz[r];
            for (int c = 0; c < xs.Length; c++)
            {
                int col = ix[c] - x0;
                double wx0 = 1 - fx[c], wx1 = fx[c];
                double value = (double)nodes[row, col] * wz0 * wx0;
                value += (double)nodes[row, col + 1] * wz0 * wx1;
                value += (double)nodes[row + 1, col] * wz1 * wx0;
                value += (double)nodes[row + 1, col + 1] * wz1 * wx1;
                output[r, c] = (float)value;
            }
        }
    }

    private static void CubicWeights(double t, out double w0, out double w1, out double w2, out double w3)
    {
        w0 = -0.5 * t + t * t - 0.5 * t * t * t;
        w1 = 1 - 2.5 * t * t + 1.5 * t * t * t;
        w2 = 0.5 * t + 2 * t * t - 1.5 * t * t * t;
        w3 = -0.5 * t * t + 0.5 * t * t * t;
    }

    /// <summary>Separable bicubic interpolation of the base grid: convolve the used rows along X first, then along Z.</summary>
    private float[,] BaseNodes(double[] nx, double[] nz)
    {
        int cols = nx.Length, rows = nz.Length;
        var tapX = new int[cols, 4];
        var weightX = new double[cols, 4];
        for (int c = 0; c < cols; c++)
        {
            double x = nx[c] / nearSpacing;
            int i0 = (int)Math.Floor(x);
            CubicWeights(x - i0, out weightX[c, 0], out weightX[c, 1], out weightX[c, 2], out weightX[c, 3]);
            for (int i = 0; i < 4; i++) tapX[c, i] = Mathf.Clamp(i0 + i - 1, 0, nearCols - 1);
        }
        var band = new Dictionary<int, double[]>();
        double[] Band(int sourceRow)
        {
            if (band.TryGetValue(sourceRow, out double[] values)) return values;
            values = new double[cols];
            int offset = sourceRow * nearCols;
            for (int i = 0; i < 4; i++)
                for (int c = 0; c < cols; c++)
                    values[c] += near[offset + tapX[c, i]] * weightX[c, i];
            band[sourceRow] = values;
            return values;
        }
        var result = new float[rows, cols];
        var weightZ = new double[4];
        for (int r = 0; r < rows; r++)
        {
            double z = nz[r] / nearSpacing;
            int j0 = (int)Math.Floor(z);
            CubicWeights(z - j0, out weightZ[0], out weightZ[1], out weightZ[2], out weightZ[3]);
            var sum = new double[cols];
            for (int j = 0; j < 4; j++)
            {
                double[] source = Band(Mathf.Clamp(j0 + j - 1, 0, nearRows - 1));
                for (int c = 0; c < cols; c++) sum[c] += source[c] * weightZ[j];
            }
            for (int c = 0; c < cols; c++) result[r, c] = (float)sum[c];
        }
        return result;
    }

    private void ApplyEdits(double[] nx, double[] nz, float[,] nodes)
    {
        if (editedCells.Count == 0) return;
        for (int r = 0; r < nz.Length; r++)
        {
            int cellZ = Math.Min((int)Math.Floor(nz[r] / cellSize), cellsY - 1);
            int localZ = (int)((nz[r] - cellZ * cellSize) / dynamicSpacing);
            for (int c = 0; c < nx.Length; c++)
            {
                int cellX = Math.Min((int)Math.Floor(nx[c] / cellSize), cellsX - 1);
                if (!editedCells.TryGetValue(new Vector2Int(cellX, cellZ), out float[] data)) continue;
                int localX = (int)((nx[c] - cellX * cellSize) / dynamicSpacing);
                nodes[r, c] = data[localZ * editedSize + localX];
            }
        }
    }
}
