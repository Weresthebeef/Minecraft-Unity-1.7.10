using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public partial class World
{
    private readonly HashSet<Vector3Int> pendingBlockUpdates = new();
    private readonly Queue<Vector3Int> blockToUpdate = new();
    [HideInInspector]
    public List<ChunkRenderer> chunksToUpdate = new List<ChunkRenderer>();
    public Queue<ChunkRenderer.MeshChunkObject> chunksToUpdateMesh = new();
    public object chunkUpdateThreadLock = new object();
    private Task chunkUpdateTask;

    private async Task RebuildQueuedChunk()
    {
        ChunkRenderer renderer;
        lock (chunkUpdateThreadLock)
        {
            if (chunksToUpdate.Count == 0) return;
            renderer = chunksToUpdate[0];
            chunksToUpdate.RemoveAt(0);
        }
        if (renderer == null) return;

        var data = renderer.ChunkData;
        try
        {
            var meshData = await Task.Run(data.GetMeshData, taskTokenSource.Token);
            if (this != null && isActiveAndEnabled && renderer != null && renderer.ChunkData == data)
            {
                renderer.RenderMesh(meshData);
            }
        }
        catch (System.OperationCanceledException)
        {
            // The world closed while this mesh was queued.
        }
        catch (System.Exception error)
        {
            Debug.LogException(error);
        }
    }
    
    public void AddChunkToUpdate(ChunkRenderer chunk, bool first = false)
    {
        if (chunk == null) return;

        lock (chunkUpdateThreadLock)
        {
            if(!chunksToUpdate.Contains(chunk))
            {
                if (first)
                {
                    chunksToUpdate.Insert(0, chunk);
                }
                else
                {
                    chunksToUpdate.Add(chunk);
                }
                
            }
        }
    }

    private void Update()
    {
        if (IsWorldCreated)
        {
            UpdateBlocks();
            if (chunkUpdateTask == null || chunkUpdateTask.IsCompleted)
            {
                chunkUpdateTask = RebuildQueuedChunk();
            }
        }

        //TODO: remove this because it is slow
        var mainCamera = Camera.main;
        if (mainCamera != null)
        {
            mainCamera.backgroundColor = Color.Lerp(nightColor, dayColor, skyLightMultiplier * (1 + 1 / 9f));
        }
        
        // if (Input.GetKeyDown(KeyCode.L))
        // {
        //     WorldServer.instance.RequestChunk(Vector3Int.zero);
        // }

        if (chunksToUpdateMesh.Count > 0)
        {
            var data = chunksToUpdateMesh.Dequeue();
            if (data.chunk != null)
            {
                data.chunk.RenderMesh(data.meshData);
            }
        }
    }

    public void QueueBlockUpdate(Vector3Int position)
    {
        if (pendingBlockUpdates.Add(position))
        {
            blockToUpdate.Enqueue(position);
        }
    }

    private void UpdateBlocks()
    {
        var count = Mathf.Min(blockToUpdate.Count, 128);
        for (var index = 0; index < count; index++)
        {
            var position = blockToUpdate.Dequeue();
            pendingBlockUpdates.Remove(position);
            var block = GetBlock(position);
            if (block != null && block.type != BlockType.Nothing)
            {
                block.OnBlockUpdate();
            }
        }
    }
}
