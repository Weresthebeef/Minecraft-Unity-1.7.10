using UnityEngine;

public class StoneLayerHandler : BlockLayerHandler
{
    protected override bool TryHandling(ChunkData chunk,Vector3Int worldPos, Vector3Int localPos, int surfaceHeightNoise, Vector3Int mapSeedOffset)
    {
        return false;
    }
}
