using System.Reflection;
using System.Text;
using Raylib_cs;

namespace ProceduralWorld.Features.Rendering;

/// <summary>
/// Loads embedded GLSL shaders for Desktop OpenGL 3.3 (#version 330)
/// or Browser WebGL 1 / OpenGL ES 2.0 (#version 100, Raylib-cs 8.1.0 browser-wasm).
/// </summary>
public static class ShaderLoader
{
    public static string LoadResourceText(string logicalName)
    {
        Assembly asm = typeof(ShaderLoader).Assembly;
        using Stream? stream = asm.GetManifestResourceStream(logicalName);
        if (stream is null)
            throw new InvalidOperationException($"Missing embedded shader resource '{logicalName}'.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static Shader LoadDesktop330(string vertexResource, params string[] fragmentResources)
    {
        const string header = "#version 330\n";
        string vert = header + LoadResourceText(vertexResource);

        var fragBuilder = new StringBuilder(header);
        foreach (string fragRes in fragmentResources)
        {
            fragBuilder.AppendLine();
            fragBuilder.AppendLine(LoadResourceText(fragRes));
        }

        return Raylib.LoadShaderFromMemory(vert, fragBuilder.ToString());
    }

    public static Shader LoadWebEs100(string vertexResource, string fragmentResource)
    {
        string vert = LoadResourceText(vertexResource);
        string frag = LoadResourceText(fragmentResource);
        return Raylib.LoadShaderFromMemory(vert, frag);
    }
}
