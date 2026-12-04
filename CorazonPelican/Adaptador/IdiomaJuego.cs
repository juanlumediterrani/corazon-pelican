using StardewValley;

namespace CorazonPelican.Adaptador
{
    internal static class IdiomaJuego
    {
        // En cooperativo se lee en el proceso que gobierna a los NPC: el anfitrión.
        public static string Actual
        {
            get
            {
                var codigo = LocalizedContentManager.LanguageCodeString(LocalizedContentManager.CurrentLanguageCode);
                return string.IsNullOrWhiteSpace(codigo) ? "en" : codigo.Trim().Replace('_', '-').ToLowerInvariant();
            }
        }
    }
}
