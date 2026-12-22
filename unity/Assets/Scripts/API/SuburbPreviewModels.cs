using System;

namespace GeneratedModels
{
    [Serializable]
    public class SuburbPreviewHouse
    {
        public float[][] polygon;
        public int variant;
        public int floors = 1;
    }

    [Serializable]
    public class SuburbPreviewPayload
    {
        public float road_width = 6f;
        public float[][][] streets;
        public SuburbPreviewHouse[] houses;
    }
}
