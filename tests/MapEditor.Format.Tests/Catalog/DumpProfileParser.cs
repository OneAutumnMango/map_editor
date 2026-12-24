using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using MapEditor.Format.Catalog;

namespace MapEditor.Format.Tests.Catalog
{
    /// <summary>Parses the "## Road tile profiles" blocks written by <c>[Debug] DumpScenes</c> into <see cref="ShapeProfile"/>s.</summary>
    internal static class DumpProfileParser
    {
        private static readonly Regex Header = new Regex(
            @"^### (\S+) x(\d+) mesh=(\S+) scale=\((.*?)\) rots=.*?(?: size=\((.*?)\) pivot=\((.*?)\) colliders=(\d+)| no collider)?$");
        private static readonly Regex Grid = new Regex(@"^grid (\d+)x(\d+) cell=([\d.]+)x([\d.]+)m");

        public sealed class Item { public string Name; public ShapeProfile Profile; }

        public static List<Item> Parse(string text)
        {
            var items = new List<Item>();
            var lines = text.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                var m = Header.Match(lines[i]);
                if (!m.Success) continue;
                var sc = F3(m.Groups[4].Value);
                var p = new ShapeProfile { Mesh = m.Groups[3].Value, ScaleX = sc[0], ScaleY = sc[1], ScaleZ = sc[2] };
                items.Add(new Item { Name = m.Groups[1].Value, Profile = p });
                if (!m.Groups[5].Success) { p.HasCollider = false; continue; }
                var sz = F3(m.Groups[5].Value);
                p.SizeX = sz[0]; p.SizeY = sz[1]; p.SizeZ = sz[2];
                var g = Grid.Match(lines[++i]);
                int nx = int.Parse(g.Groups[1].Value), nz = int.Parse(g.Groups[2].Value);
                p.Cell = float.Parse(g.Groups[3].Value, CultureInfo.InvariantCulture);
                p.Height = new float?[nz, nx];
                p.Border = new bool[nz, nx];
                for (int row = 0; row < nz; row++)
                {
                    var cells = lines[++i].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    for (int x = 0; x < nx; x++)
                    {
                        if (cells[x] == "#") p.Border[row, x] = true;
                        else if (cells[x] != ".") p.Height[row, x] = float.Parse(cells[x], CultureInfo.InvariantCulture);
                    }
                }
            }
            return items;
        }

        private static float[] F3(string s) => s.Split(',').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray();
    }
}
