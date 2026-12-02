using System.Text;
using System.Text.RegularExpressions;
using CorazonPelican.Core.Dialogo;

namespace CorazonPelican.Tests;

/// <summary>
/// Guardas automatizadas del Project Brain (EST-001 v1.2 de Niu D'Ocells, CP-906).
/// Verifican sin red ni juego vivo la integridad de AGENTS.md, ADRs, contrato Pelican 4Ever y backlog.
/// </summary>
public class BrainContractTests
{
    [Fact]
    public void Agents_md_cumple_limites_y_estructura_operativa()
    {
        var rutaAgents = Repo.Ruta("AGENTS.md");
        var rutaClaude = Repo.Ruta("CLAUDE.md");

        Assert.True(File.Exists(rutaAgents), "Falta AGENTS.md en la raíz del repositorio.");
        Assert.True(File.Exists(rutaClaude), "Falta CLAUDE.md en la raíz del repositorio.");

        var texto = File.ReadAllText(rutaAgents, Encoding.UTF8);
        var bytes = File.ReadAllBytes(rutaAgents);
        var lineas = File.ReadAllLines(rutaAgents, Encoding.UTF8);

        Assert.False(texto.StartsWith("---\n", StringComparison.Ordinal) || texto.StartsWith("---\r\n", StringComparison.Ordinal),
            "AGENTS.md no debe incluir frontmatter YAML.");
        Assert.True(lineas.Length < 150, $"AGENTS.md excede 149 líneas ({lineas.Length}).");
        Assert.True(bytes.Length < 20_480, $"AGENTS.md excede 20 KB ({bytes.Length} bytes).");

        foreach (var exclusion in new[]
        {
            "docs/archive/**",
            "docs/verifications/**",
            "docs/spikes/**",
            "backlog/reportes/**",
            "**/*.en.md",
            "**/*.zh-CN.md",
        })
        {
            Assert.Contains(exclusion, texto, StringComparison.Ordinal);
        }

        Assert.Contains("Orden de precedencia", texto, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Enrutamiento Condicional", texto, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("write-back", texto, StringComparison.OrdinalIgnoreCase);

        var textoClaude = File.ReadAllText(rutaClaude, Encoding.UTF8);
        Assert.Contains("@AGENTS.md", textoClaude, StringComparison.Ordinal);
    }

    [Fact]
    public void Adrs_indexados_sin_colisiones_y_con_metadatos_en_cabecera()
    {
        var rutaDocsReadme = Repo.Ruta("docs", "README.md");
        var dirAdr = Repo.Ruta("docs", "adr");
        var rutaAdrReadme = Path.Combine(dirAdr, "README.md");

        Assert.True(File.Exists(rutaDocsReadme), "Falta docs/README.md.");
        Assert.True(File.Exists(rutaAdrReadme), "Falta docs/adr/README.md.");
        Assert.False(File.Exists(Path.Combine(dirAdr, ".gitkeep")), "Debe retirarse docs/adr/.gitkeep.");

        var indiceAdr = File.ReadAllText(rutaAdrReadme, Encoding.UTF8);
        var archivosAdr = Directory.GetFiles(dirAdr, "*.md")
            .Select(Path.GetFileName)
            .Where(nombre => nombre is not null && Regex.IsMatch(nombre, @"^\d{4}-.+\.md$"))
            .Cast<string>()
            .OrderBy(nombre => nombre, StringComparer.Ordinal)
            .ToList();

        Assert.True(archivosAdr.Count >= 7, $"Se esperaban al menos 7 ADRs (0001..0007), hay {archivosAdr.Count}.");

        var idsVistos = new HashSet<string>(StringComparer.Ordinal);
        foreach (var archivo in archivosAdr)
        {
            var id = archivo[..4];
            Assert.True(idsVistos.Add(id), $"Colisión de numeración ADR para id {id} ({archivo}).");
            Assert.Contains(archivo, indiceAdr, StringComparison.Ordinal);

            var cabecera = string.Join("\n", File.ReadAllLines(Path.Combine(dirAdr, archivo), Encoding.UTF8).Take(20));
            Assert.Contains("* **Estado:**", cabecera, StringComparison.Ordinal);
            Assert.Contains("* **Fecha:**", cabecera, StringComparison.Ordinal);
            Assert.Contains("* **Ámbito:**", cabecera, StringComparison.Ordinal);
        }

        for (var n = 1; n <= 7; n++)
        {
            Assert.Contains($"{n:D4}", idsVistos);
        }
    }

    [Fact]
    public void Raiz_de_docs_limpia_y_skills_locales_validas()
    {
        Assert.True(File.Exists(Repo.Ruta("docs", "archive", "README.md")), "Falta docs/archive/README.md.");
        Assert.True(File.Exists(Repo.Ruta("docs", "verifications", "README.md")), "Falta docs/verifications/README.md.");

        var archivosRaizDocs = Directory.GetFiles(Repo.Ruta("docs"), "*.md")
            .Select(Path.GetFileName)
            .Cast<string>()
            .ToList();

        foreach (var nombre in archivosRaizDocs)
        {
            Assert.False(Regex.IsMatch(nombre, @"^(202\d-|PLAN_|VERIFY_)", RegexOptions.IgnoreCase),
                $"Informe o plan temporal prohibido en raíz de docs/: {nombre}");
        }

        var dirSkills = Repo.Ruta(".agents", "skills");
        var skills = Directory.GetDirectories(dirSkills).OrderBy(d => d, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(skills);

        foreach (var skillDir in skills)
        {
            var skillMd = Path.Combine(skillDir, "SKILL.md");
            Assert.True(File.Exists(skillMd), $"Falta SKILL.md en {skillDir}");
            var lineas = File.ReadAllLines(skillMd, Encoding.UTF8);
            Assert.True(lineas.Length >= 4 && lineas[0].Trim() == "---", $"Falta frontmatter YAML inicial en {skillMd}");
            var cierre = Array.FindIndex(lineas, 1, l => l.Trim() == "---");
            Assert.True(cierre > 1, $"Falta cierre de frontmatter YAML en {skillMd}");

            var frontmatter = string.Join("\n", lineas.Skip(1).Take(cierre - 1));
            Assert.Matches(@"(?m)^name:\s*\S+", frontmatter);
            Assert.Matches(@"(?m)^description:\s*\S+", frontmatter);
        }
    }

    [Fact]
    public void Contrato_pelican4ever_documenta_constantes_del_puente()
    {
        var ruta = Repo.Ruta("docs", "contrato-pelican4ever.md");
        Assert.True(File.Exists(ruta), "Falta docs/contrato-pelican4ever.md.");

        var contenido = File.ReadAllText(ruta, Encoding.UTF8);
        for (var seccion = 1; seccion <= 5; seccion++)
        {
            Assert.Contains($"## {seccion}.", contenido, StringComparison.Ordinal);
        }

        var requeridos = new[]
        {
            ProtocoloMultijugador.ClaveDialogoPreparadoModData,
            ProtocoloMultijugador.PrefijoDialogoUltimoModData,
            ProtocoloMultijugador.MsgDialogoIniciar,
            ProtocoloMultijugador.MsgDialogoResultado,
            ProtocoloMultijugador.MsgDialogoConsumido,
            ProtocoloMultijugador.MsgDialogoEntregarIniciativa,
            ProtocoloMultijugador.MsgProrrogaSincronizarMail,
            ProtocoloMultijugador.MsgProrrogaAbrirCarta,
            ProtocoloMultijugador.MsgProrrogaMostrarPregunta,
            ProtocoloMultijugador.MsgProrrogaResponderCarta,
            ProtocoloMultijugador.MsgProrrogaInvalidarMail,
            "CorazonPelican.Control",
            "CorazonPelican.Talla/",
            "CorazonPelican.DialogoActivo",
            "CorazonPelican.Dialogo.ClienteIdioma",
        };

        foreach (var constante in requeridos)
        {
            Assert.Contains(constante, contenido, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Indice_backlog_coincide_con_estado_de_cada_tarea()
    {
        var indice = File.ReadAllText(Repo.Ruta("backlog", "README.md"), Encoding.UTF8);
        var estadosPorId = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(
            indice,
            @"^\|\s*\[(CP-\d+)\]\([^)]+\)\s*\|[^|]+\|[^|]+\|[^|]+\|[^|]+\|\s*(\S+)\s*\|",
            RegexOptions.Multiline))
        {
            Assert.True(estadosPorId.TryAdd(m.Groups[1].Value, m.Groups[2].Value),
                $"Fila duplicada en backlog/README.md para {m.Groups[1].Value}");
        }

        var ficherosTarea = Directory.GetFiles(Repo.Ruta("backlog", "tareas"), "CP-*.md")
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(ficherosTarea);

        foreach (var fichero in ficherosTarea)
        {
            var texto = File.ReadAllText(fichero, Encoding.UTF8);
            var idMatch = Regex.Match(texto, @"(?m)^id:\s*(\S+)");
            var estadoMatch = Regex.Match(texto, @"(?m)^estado:\s*(\S+)");
            Assert.True(idMatch.Success, $"Falta campo id: en {fichero}");
            Assert.True(estadoMatch.Success, $"Falta campo estado: en {fichero}");

            var id = idMatch.Groups[1].Value;
            var estado = estadoMatch.Groups[1].Value;
            Assert.True(estadosPorId.TryGetValue(id, out var estadoEnIndice),
                $"La tarea {id} ({Path.GetFileName(fichero)}) falta en la tabla de backlog/README.md.");
            Assert.Equal(estado, estadoEnIndice);
        }
    }
}
