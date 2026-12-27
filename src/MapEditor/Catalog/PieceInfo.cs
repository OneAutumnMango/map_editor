using System.Collections.Generic;
using UnityEngine;

namespace MapEditor.Catalog
{
    public enum PieceKind { Tile, Prop }

    /// <summary>Metadata for one harvested piece.</summary>
    public class PieceInfo
    {
        /// <summary>
        /// Stable id, unique in the catalog and independent of level order:
        /// <c>tile/&lt;mesh&gt;/&lt;scaleKey&gt;/&lt;usage&gt;/&lt;level&gt;</c> or <c>biome/&lt;prefab&gt;/&lt;path&gt;</c>
        /// (see <see cref="MapEditor.Format.Catalog.PieceIds"/>). Older ids resolve through <see cref="Aliases"/>.
        /// </summary>
        public string Id;
        public string DisplayName;
        /// <summary>Tiles: level asset name (<c>Level.name</c>) the piece comes from. Scenery: the biome prefab name.</summary>
        public string SourceLevel;
        public PieceKind Kind;
        /// <summary>
        /// World-space AABB of the piece's meshes with its pivot at the origin and
        /// <see cref="NativeRotation"/>/<see cref="NativeScale"/> applied (i.e. relative to the pivot).
        /// </summary>
        public Bounds Bounds;
        /// <summary>
        /// Rotation the piece is built with when a map's <c>rot</c> is identity. Tiles: the representative
        /// instance's rotation with its world yaw removed (road pieces: exactly Euler(270,0,0)). Props: as in the prefab.
        /// </summary>
        public Quaternion NativeRotation;
        /// <summary>lossyScale of the source object in its level.</summary>
        public Vector3 NativeScale;
        /// <summary>Tiles only: LevelTileObjects nested inside the prototype (e.g. Border tiles), excluding the root.
        /// The builder must give each of them a unique tile id too.</summary>
        public int NestedTileCount;

        /// <summary>Family (tree top level), see <see cref="MapEditor.Format.Catalog.PieceFamilies"/>. "Traps": a game
        /// obstacle proxy (<see cref="ObstacleCatalog"/>), with its ObstacleType in ShapeCode and ShapeLabel.</summary>
        public string Family;
        /// <summary>Tiles: R### / Border### code. Scenery: biome name.</summary>
        public string ShapeCode;
        /// <summary>Tiles: readable shape label, e.g. "R10 flat". Scenery: top-level group in the biome prefab.</summary>
        public string ShapeLabel;
        /// <summary>Tiles: road / upside-down / vertical / other (<see cref="MapEditor.Format.Catalog.PieceUsage"/>). Props: null.</summary>
        public string Usage;
        /// <summary>Tiles: mesh name (e.g. R001B101). Props: null.</summary>
        public string Mesh;
        /// <summary>Rounded lossyScale, e.g. "100x100x100".</summary>
        public string ScaleKey;
        /// <summary>Stock instances this entry stands for (tiles: in its source level).</summary>
        public int InstanceCount = 1;
        /// <summary>
        /// Surface applied when the map piece names none. Null for catalog pieces; set on an alias template whose
        /// old instance had another surface than the canonical piece's representative.
        /// </summary>
        public string DefaultSurface;
        /// <summary>Old ids that resolve to this piece (ordinal-sorted).</summary>
        public IReadOnlyList<string> Aliases = System.Array.Empty<string>();

        internal PieceInfo CloneWith(string id, Quaternion rotation, Vector3 scale)
        {
            var c = (PieceInfo)MemberwiseClone();
            c.Id = id;
            c.NativeRotation = rotation;
            c.NativeScale = scale;
            return c;
        }
    }

    /// <summary>A catalog entry: info plus an inactive, ready-to-clone prototype under the catalog root.</summary>
    public class PieceTemplate
    {
        public PieceInfo Info;
        /// <summary>
        /// Inactive. Pivot at the origin with native rotation/scale. Tile meshes already swapped to
        /// their non-batched mesh; every tile MeshCollider has a layer-16 (RoadCombined) copy as a child.
        /// Alias templates share their canonical piece's prototype (the builder sets rotation and scale itself).
        /// </summary>
        public GameObject Prototype;
    }
}
