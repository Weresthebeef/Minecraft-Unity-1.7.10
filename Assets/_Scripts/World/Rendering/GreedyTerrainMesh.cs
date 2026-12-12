using System.Collections.Generic;
using UnityEngine;

internal static class GreedyTerrainMesh
{
    private readonly struct Face
    {
        public readonly Vector3Int u;
        public readonly Vector3Int v;
        public readonly Vector3Int origin;
        public readonly Vector3Int normal;
        public readonly Vector2 tile;
        public readonly Vector2 tileSize;
        public readonly float sky;
        public readonly float block;

        public Face(MeshData mesh, int vertex)
        {
            u = Vector3Int.RoundToInt(mesh.vertices[vertex + 3] - mesh.vertices[vertex]);
            v = Vector3Int.RoundToInt(mesh.vertices[vertex + 1] - mesh.vertices[vertex]);
            origin = Vector3Int.RoundToInt(mesh.vertices[vertex]);
            normal = Vector3Int.RoundToInt(Vector3.Cross(v, u));
            tile = mesh.uv[vertex];
            tileSize = mesh.uv[vertex + 2] - tile;
            sky = mesh.skyLight[vertex];
            block = mesh.blockLight[vertex];
        }

        public (Vector3Int, Vector3Int, Vector2, Vector2, float, float) At(Vector3Int position)
        {
            return (position, normal, tile, tileSize, sky, block);
        }

        public bool CanMerge(MeshData mesh, int vertex)
        {
            if (mesh.nonCubeFaces?.Contains(vertex) == true ||
                u.sqrMagnitude != 1 || v.sqrMagnitude != 1 || normal.sqrMagnitude != 1 ||
                !Mathf.Approximately(tileSize.x, BlockDataManager.tileSizeX) ||
                !Mathf.Approximately(tileSize.y, BlockDataManager.tileSizeY)) return false;

            for (var corner = vertex; corner < vertex + 4; corner++)
            {
                if (mesh.sides[corner] != Vector3.zero || mesh.skyLight[corner] != sky ||
                    mesh.blockLight[corner] != block) return false;
            }

            // Half-block faces can round to full-sized edges, so check the original geometry.
            var first = mesh.vertices[vertex];
            return ((Vector3)origin + Vector3.one * 0.0005f - first).sqrMagnitude < 0.000001f &&
                (mesh.vertices[vertex + 3] - first - (Vector3)u).sqrMagnitude < 0.000001f &&
                (mesh.vertices[vertex + 1] - first - (Vector3)v).sqrMagnitude < 0.000001f;
        }
    }

    public static MeshData Merge(MeshData source)
    {
        var candidates = new HashSet<(Vector3Int, Vector3Int, Vector2, Vector2, float, float)>();
        for (var vertex = 0; vertex < source.vertices.Count; vertex += 4)
        {
            var face = new Face(source, vertex);
            if (face.CanMerge(source, vertex)) candidates.Add(face.At(face.origin));
        }
        if (candidates.Count < 2) return source;

        var result = new MeshData(false)
        {
            transparentMesh = source.transparentMesh,
            atlasRepeat = new List<Vector4>()
        };
        for (var vertex = 0; vertex < source.vertices.Count; vertex += 4)
        {
            var face = new Face(source, vertex);
            if (!face.CanMerge(source, vertex))
            {
                CopyFace(source, result, vertex);
                continue;
            }
            if (!candidates.Remove(face.At(face.origin))) continue;

            var left = 0;
            while (candidates.Remove(face.At(face.origin + face.u * (left - 1)))) left--;
            var right = 1;
            while (candidates.Remove(face.At(face.origin + face.u * right))) right++;
            var width = right - left;

            var bottom = 0;
            while (TakeRow(candidates, face, left, right, bottom - 1)) bottom--;
            var top = 1;
            while (TakeRow(candidates, face, left, right, top)) top++;
            var height = top - bottom;

            if (width == 1 && height == 1)
            {
                CopyFace(source, result, vertex);
                continue;
            }

            var start = source.vertices[vertex] + (Vector3)(face.u * left + face.v * bottom);
            result.vertices.Add(start);
            result.vertices.Add(start + (Vector3)face.v * height);
            result.vertices.Add(start + (Vector3)face.u * width + (Vector3)face.v * height);
            result.vertices.Add(start + (Vector3)face.u * width);
            result.atlasRepeat.Add(new Vector4(face.tileSize.x, face.tileSize.y, 0, 0));
            result.atlasRepeat.Add(new Vector4(face.tileSize.x, face.tileSize.y, 0, height));
            result.atlasRepeat.Add(new Vector4(face.tileSize.x, face.tileSize.y, width, height));
            result.atlasRepeat.Add(new Vector4(face.tileSize.x, face.tileSize.y, width, 0));
            for (var corner = 0; corner < 4; corner++)
            {
                result.uv.Add(face.tile);
                result.skyLight.Add(face.sky);
                result.blockLight.Add(face.block);
                result.sides.Add(Vector3.zero);
            }
            result.AddQuadTriangles();
        }
        return result.vertices.Count < source.vertices.Count ? result : source;
    }

    private static bool TakeRow(HashSet<(Vector3Int, Vector3Int, Vector2, Vector2, float, float)> candidates,
        Face face, int left, int right, int row)
    {
        var rowOrigin = face.origin + face.v * row;
        for (var column = left; column < right; column++)
        {
            if (!candidates.Contains(face.At(rowOrigin + face.u * column))) return false;
        }
        for (var column = left; column < right; column++)
        {
            candidates.Remove(face.At(rowOrigin + face.u * column));
        }
        return true;
    }

    private static void CopyFace(MeshData source, MeshData result, int vertex)
    {
        for (var corner = vertex; corner < vertex + 4; corner++)
        {
            result.vertices.Add(source.vertices[corner]);
            result.uv.Add(source.uv[corner]);
            result.skyLight.Add(source.skyLight[corner]);
            result.blockLight.Add(source.blockLight[corner]);
            result.sides.Add(source.sides[corner]);
            result.atlasRepeat.Add(Vector4.zero);
        }
        result.AddQuadTriangles();
    }
}
