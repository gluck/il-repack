using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using ILRepacking;
using Mono.Cecil;
using NUnit.Framework;

namespace ILRepack.Tests
{
    public class ConfigMergerTests
    {
        [Test]
        public void Process_MovesConfigSectionsToFirstChild()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "ilrepack-configmerger-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string mainAssembly = Path.Combine(tempDir, "Main.exe");
                string libraryAssembly = Path.Combine(tempDir, "Library.dll");
                File.WriteAllText(mainAssembly + ".config",
                    "<configuration><startup><supportedRuntime version=\"v4.0\"/></startup></configuration>");
                File.WriteAllText(libraryAssembly + ".config",
                    "<configuration><configSections><section name=\"entityFramework\" type=\"X\"/></configSections><appSettings><add key=\"a\" value=\"b\"/></appSettings></configuration>");

                string outputFile = Path.Combine(tempDir, "Merged.exe");
                var repack = new ILRepacking.ILRepack(new RepackOptions { OutputFile = outputFile }, new NullLogger())
                {
                    MergedAssemblyFiles = new List<string> { mainAssembly, libraryAssembly }
                };
                typeof(ILRepacking.ILRepack)
                    .GetProperty("MergedAssemblies", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(repack, new List<AssemblyDefinition>());

                ConfigMerger.Process(repack);

                var document = XDocument.Load(outputFile + ".config");
                Assert.That(document.Root.Elements().First().Name.LocalName, Is.EqualTo("configSections"));
                Assert.That(
                    document.Root.Element("configSections").Element("section").Attribute("name").Value,
                    Is.EqualTo("entityFramework"));
                Assert.That(document.Root.Element("appSettings").Element("add").Attribute("key").Value, Is.EqualTo("a"));
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        private sealed class NullLogger : ILogger
        {
            public bool ShouldLogVerbose { get; set; }
            public void Error(string msg) { }
            public void Warn(string msg) { }
            public void Info(string msg) { }
            public void Verbose(string msg) { }
        }
    }
}
