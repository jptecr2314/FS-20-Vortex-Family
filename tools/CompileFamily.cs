using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

// Keep the release compiler inputs independent of the local checkout path.
internal static class CompileFamily
{
    private static int Main(string[] args)
    {
        string compiler = Path.GetFullPath(args[0]);
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string name = new AssemblyName(e.Name).Name;
            if (name != Path.GetFileName(name)) return null;
            string path = Path.Combine(compiler, name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        return Emit(args[1], args[2], args.Skip(3).ToArray());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Emit(string root, string output, string[] inputs)
    {
        int sources = Array.IndexOf(inputs, "--sources");
        int resources = Array.IndexOf(inputs, "--resources");
        if (sources < 1 || resources <= sources + 1 || (inputs.Length - resources - 1) % 2 != 0)
            throw new ArgumentException("Expected references, source paths and resource pairs.");

        var references = inputs.Take(sources).Select(f => MetadataReference.CreateFromFile(f));
        var options = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = inputs.Skip(sources + 1).Take(resources - sources - 1)
            .Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, f)),
                options, "/_/src/" + f, Encoding.UTF8));
        var embedded = Enumerable.Range(0, (inputs.Length - resources - 1) / 2).Select(i =>
        {
            int index = resources + 1 + 2 * i;
            string file = Path.Combine(root, inputs[index]);
            return new ResourceDescription(inputs[index + 1], () => File.OpenRead(file), true);
        }).ToArray();
        var compilation = CSharpCompilation.Create(Path.GetFileNameWithoutExtension(output),
            trees, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, deterministic: true));
        using (var stream = new MemoryStream())
        {
            var result = compilation.Emit(stream, manifestResources: embedded);
            foreach (var diagnostic in result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning))
                Console.Error.WriteLine(diagnostic);
            if (!result.Success) return 1;
            File.WriteAllBytes(output, stream.ToArray());
        }
        return 0;
    }
}
