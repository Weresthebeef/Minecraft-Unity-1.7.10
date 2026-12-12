using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

internal sealed class BlockAtlasEditor : EditorWindow
{
    private sealed class Tile
    {
        public Vector2Int position;
        public Texture2D texture;
    }

    private readonly List<Tile> tiles = new List<Tile>();
    private BlockDataSO blockData;
    private Texture2D baseAtlas;
    private Vector2 scrollPosition;

    [MenuItem("Tools/Blocks/Texture Atlas")]
    private static void Open()
    {
        GetWindow<BlockAtlasEditor>("Block Texture Atlas");
    }

    private void OnEnable()
    {
        if (blockData == null)
        {
            blockData = AssetDatabase.LoadAssetAtPath<BlockDataSO>("Assets/Block Data.asset");
        }
        if (baseAtlas == null)
        {
            baseAtlas = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/sprites.psd");
        }
    }

    private void OnGUI()
    {
        blockData = (BlockDataSO)EditorGUILayout.ObjectField("Block data", blockData, typeof(BlockDataSO), false);
        baseAtlas = (Texture2D)EditorGUILayout.ObjectField("Base atlas", baseAtlas, typeof(Texture2D), false);
        EditorGUILayout.LabelField("Tile coordinates start at the bottom-left (0, 0).", EditorStyles.wordWrappedLabel);

        scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition);
        for (var index = 0; index < tiles.Count; index++)
        {
            var tile = tiles[index];
            using (new EditorGUILayout.HorizontalScope())
            {
                tile.position = EditorGUILayout.Vector2IntField(GUIContent.none, tile.position);
                tile.texture = (Texture2D)EditorGUILayout.ObjectField(tile.texture, typeof(Texture2D), false);
                if (GUILayout.Button("Remove", GUILayout.Width(65)))
                {
                    tiles.RemoveAt(index--);
                }
            }
        }
        EditorGUILayout.EndScrollView();

        if (GUILayout.Button("Add replacement tile"))
        {
            tiles.Add(new Tile());
        }
        using (new EditorGUI.DisabledScope(blockData == null || baseAtlas == null || tiles.Count == 0))
        {
            if (GUILayout.Button("Save new atlas"))
            {
                try
                {
                    SaveAtlas();
                }
                catch (Exception error)
                {
                    EditorUtility.DisplayDialog("Could not save atlas", error.Message, "OK");
                }
            }
        }
    }

    private void SaveAtlas()
    {
        var grid = new Vector2Int(GetGridSize(blockData.textureSizeX), GetGridSize(blockData.textureSizeY));
        var atlas = CopyBaseAtlas(baseAtlas);
        try
        {
            if (atlas.width % grid.x != 0 || atlas.height % grid.y != 0)
            {
                throw new InvalidOperationException("The atlas dimensions must divide evenly into the block data's tile grid.");
            }

            var tileSize = new Vector2Int(atlas.width / grid.x, atlas.height / grid.y);
            var occupied = new HashSet<Vector2Int>();
            foreach (var tile in tiles)
            {
                var position = tile.position;
                if (position.x < 0 || position.x >= grid.x || position.y < 0 || position.y >= grid.y)
                {
                    throw new InvalidOperationException($"Tile {position} is outside the {grid.x} × {grid.y} grid.");
                }
                if (!occupied.Add(position))
                {
                    throw new InvalidOperationException($"Tile {position} has more than one replacement.");
                }

                var source = ReadPng(tile.texture);
                try
                {
                    if (source.width != tileSize.x || source.height != tileSize.y)
                    {
                        throw new InvalidOperationException($"Tile {position} needs a {tileSize.x} × {tileSize.y} PNG.");
                    }

                    atlas.SetPixels(position.x * tileSize.x, position.y * tileSize.y,
                        tileSize.x, tileSize.y, source.GetPixels());
                }
                finally
                {
                    DestroyImmediate(source);
                }
            }

            var path = EditorUtility.SaveFilePanelInProject("Save block atlas", "block_atlas_custom", "png",
                "Choose a new PNG path for the atlas.");
            if (string.IsNullOrEmpty(path)) return;
            if (File.Exists(path))
            {
                throw new IOException("Choose a new filename to keep the existing texture and its references intact.");
            }

            atlas.Apply();
            File.WriteAllBytes(path, atlas.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = Mathf.Max(importer.maxTextureSize,
                Mathf.NextPowerOfTwo(Mathf.Max(atlas.width, atlas.height)));
            importer.SaveAndReimport();
            EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Texture2D>(path));
        }
        finally
        {
            DestroyImmediate(atlas);
        }
    }

    private static int GetGridSize(float uvTileSize)
    {
        if (!(uvTileSize > 0f && uvTileSize <= 1f))
        {
            throw new InvalidOperationException("Block data must use normalized tile sizes between zero and one.");
        }

        var count = Mathf.RoundToInt(1f / uvTileSize);
        if (count < 1 || !Mathf.Approximately(uvTileSize * count, 1f))
        {
            throw new InvalidOperationException("The block data's tile sizes must define a whole-number grid.");
        }
        return count;
    }

    private static Texture2D ReadPng(Texture2D asset)
    {
        var path = AssetDatabase.GetAssetPath(asset);
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Select a PNG from the project's Assets folder for each replacement.");
        }

        var bytes = File.ReadAllBytes(path);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (texture.LoadImage(bytes)) return texture;

        DestroyImmediate(texture);
        throw new InvalidOperationException($"Unity could not read {path} as a PNG.");
    }

    private static Texture2D CopyBaseAtlas(Texture2D source)
    {
        if (AssetDatabase.GetAssetPath(source).EndsWith(".png", StringComparison.OrdinalIgnoreCase))
        {
            return ReadPng(source);
        }

        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(source.width, source.height, 0,
            RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            return copy;
        }
        catch
        {
            DestroyImmediate(copy);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
        }
    }
}
