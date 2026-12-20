using System;
using System.Collections.Generic;

namespace GeneratedModels
{
    /// <summary>
    /// Response from GET /api/v1/suburb-visuals containing frozen visual geometry for all suburb residential blocks.
    /// </summary>
    [Serializable]
    public class SuburbVisualsResponse
    {
        public List<SuburbVisualBlock> blocks;
    }

    [Serializable]
    public class SuburbVisualBlock
    {
        public int block_agent_id;
        public int parcel_id;
        public string name;
        public int status;
        public bool is_annexed;
        public string profile;
        public int unlock_cost;
        public int target_population;
        public List<object> center_point;
        public List<object> polygon;
        public List<int> entrance_node_ids;
        public List<SuburbVisualNode> nodes;
        public List<SuburbVisualStreet> streets;
        public List<SuburbVisualHouse> houses;
    }

    [Serializable]
    public class SuburbVisualNode
    {
        public int node_id;
        public float[] position;
    }

    [Serializable]
    public class SuburbVisualStreet
    {
        public int path_id;
        public int path_type;
        public int path_variant;
        public int start_node_id;
        public int end_node_id;
        public List<object> start_point;
        public List<object> end_point;
        public List<object> start_control;
        public List<object> end_control;
        public List<object> waypoints;
        public bool curved;
        public int road_type;
        public int travel_direction;
    }

    [Serializable]
    public class SuburbVisualHouse
    {
        public int agent_id;
        public int variant;
        public int floors;
        public List<object> center_point;
        public List<object> polygon;
        public float rotation;
        public float visual_variant;
        public float visual_variant2;
        public float visual_variant3;
        public string color1;
        public string color2;
    }

    [Serializable]
    public class SuburbPreviewHouse
    {
        public float[][] polygon;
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
