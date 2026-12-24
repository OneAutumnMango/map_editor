using UnityEngine;

namespace MapEditor.Catalog
{
    public enum PieceKind { Tile, Prop }

    /// <summary>Metadata for one harvested piece.</summary>
    public class PieceInfo
    {
        /// <summary>"{level}/tile/{tileGuid}" or "{level}/prop/{transformPath}", unique in the catalog.</summary>
        public string Id;
        public string DisplayName;
        /// <summary>Level asset name (<c>Level.name</c>) the piece was harvested from.</summary>
        public string SourceLevel;
        public PieceKind Kind;
        /// <summary>
        /// World-space AABB of the piece's meshes with its pivot at the origin and
        /// <see cref="NativeRotation"/>/<see cref="NativeScale"/> applied (i.e. relative to the pivot).
        /// </summary>
        public Bounds Bounds;
        /// <summary>World rotation of the source object in its level.</summary>
        public Quaternion NativeRotation;
        /// <summary>lossyScale of the source object in its level.</summary>
        public Vector3 NativeScale;
        /// <summary>Tiles only: LevelTileObjects nested inside the prototype (e.g. Border tiles), excluding the root.
        /// The builder must give each of them a unique tile id too.</summary>
        public int NestedTileCount;
    }

    /// <summary>A catalog entry: info plus an inactive, ready-to-clone prototype under the catalog root.</summary>
    public class PieceTemplate
    {
        public PieceInfo Info;
        /// <summary>
        /// Inactive. Pivot at the origin with native rotation/scale. Tile meshes already swapped to
        /// their non-batched mesh; every tile MeshCollider has a layer-16 (RoadCombined) copy as a child.
        /// </summary>
        public GameObject Prototype;
    }
}
