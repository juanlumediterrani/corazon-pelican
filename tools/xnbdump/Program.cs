using System.IO.Compression;
using System.Reflection;
using System.Text;
using Microsoft.Xna.Framework.Content;

class SP : IServiceProvider { public object? GetService(Type t) => null; }

class P {
  static int Main(string[] a) {
    if (a.Length >= 4 && a[0] == "--textures") return Texturas(a);
    var cm = new ContentManager(new SP(), Path.Combine(a[0], "Content"));
    for (int i = 1; i < a.Length; i++) {
      Console.WriteLine("### " + a[i]);
      var d = cm.Load<Dictionary<string,string>>(a[i]);
      foreach (var kv in d) Console.WriteLine(kv.Key + " => " + kv.Value);
    }
    return 0;
  }

  // Uso: --textures <juego> <dir_salida> <asset> [<asset>...]  (p. ej. TileSheets/furniture)
  // Vuelca cada Texture2D (SurfaceFormat.Color) a PNG RGBA recto (des-premultiplicado).
  static int Texturas(string[] a) {
    string contenido = Path.Combine(a[1], "Content"), salida = a[2];
    var cm = new ContentManager(new SP(), contenido);
    int ok = 0;
    for (int i = 3; i < a.Length; i++) {
      string rel = a[i].Replace('\\', '/');
      if (rel.EndsWith(".xnb", StringComparison.OrdinalIgnoreCase)) rel = rel[..^4];
      string xnb = Path.Combine(contenido, rel + ".xnb");
      try {
        var (w, h, rgba) = LeerTextura(cm, xnb, rel);
        Desmultiplicar(rgba);
        string destino = Path.Combine(salida, rel + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
        File.WriteAllBytes(destino, CodificarPng(w, h, rgba));
        Console.WriteLine($"{rel} {w}x{h} -> {destino}");
        ok++;
      } catch (Exception ex) { Console.Error.WriteLine($"Omitido {rel}: {ex.Message}"); }
    }
    return ok > 0 ? 0 : 1;
  }

  static (int, int, byte[]) LeerTextura(ContentManager cm, string xnb, string nombre) {
    using var fs = File.OpenRead(xnb);
    using var br = new BinaryReader(fs, Encoding.UTF8);
    var m = typeof(ContentManager).GetMethod("GetContentReaderFromXnb", BindingFlags.NonPublic | BindingFlags.Instance)
      ?? throw new InvalidOperationException("GetContentReaderFromXnb no encontrado");
    using var cr = (ContentReader)(m.Invoke(cm, new object?[] { nombre, fs, br, null })
      ?? throw new InvalidOperationException("lector nulo"));
    int n = Leer7Bit(cr);
    var lectores = new List<string>();
    for (int i = 0; i < n; i++) { lectores.Add(cr.ReadString()); cr.ReadInt32(); }
    Leer7Bit(cr); // recursos compartidos
    int tipo = Leer7Bit(cr);
    if (tipo <= 0 || tipo > lectores.Count || !lectores[tipo - 1].Contains("Texture2DReader"))
      throw new InvalidDataException("no es Texture2D");
    int formato = cr.ReadInt32(), w = cr.ReadInt32(), h = cr.ReadInt32();
    cr.ReadInt32(); // mips
    int tam = cr.ReadInt32();
    if (formato != 0 || tam != w * h * 4) throw new InvalidDataException($"formato {formato} no soportado");
    return (w, h, cr.ReadBytes(tam));
  }

  static void Desmultiplicar(byte[] p) {
    for (int i = 0; i < p.Length; i += 4) {
      int al = p[i + 3];
      if (al == 0) { p[i] = p[i + 1] = p[i + 2] = 0; }
      else if (al < 255) for (int k = 0; k < 3; k++) p[i + k] = (byte)Math.Min(255, (p[i + k] * 255 + al / 2) / al);
    }
  }

  static int Leer7Bit(BinaryReader br) {
    int v = 0, s = 0; byte b;
    do { b = br.ReadByte(); v |= (b & 0x7F) << s; s += 7; } while ((b & 0x80) != 0);
    return v;
  }

  static byte[] CodificarPng(int w, int h, byte[] rgba) {
    var crudo = new byte[h * (w * 4 + 1)];
    for (int y = 0; y < h; y++) Buffer.BlockCopy(rgba, y * w * 4, crudo, y * (w * 4 + 1) + 1, w * 4);
    byte[] idat;
    using (var ms = new MemoryStream()) {
      using (var z = new ZLibStream(ms, CompressionLevel.Optimal, true)) z.Write(crudo, 0, crudo.Length);
      idat = ms.ToArray();
    }
    using var o = new MemoryStream();
    o.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
    var cab = new byte[13];
    Be(cab, 0, w); Be(cab, 4, h); cab[8] = 8; cab[9] = 6;
    Trozo(o, "IHDR", cab); Trozo(o, "IDAT", idat); Trozo(o, "IEND", Array.Empty<byte>());
    return o.ToArray();
  }

  static void Be(byte[] b, int i, int v) { b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v; }

  static void Trozo(Stream o, string tipo, byte[] d) {
    var t = Encoding.ASCII.GetBytes(tipo);
    var l = new byte[4]; Be(l, 0, d.Length); o.Write(l);
    o.Write(t); o.Write(d);
    uint c = 0xFFFFFFFF;
    foreach (var x in t.Concat(d)) { c ^= x; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320 : c >> 1; }
    var cc = new byte[4]; Be(cc, 0, (int)~c); o.Write(cc);
  }
}
