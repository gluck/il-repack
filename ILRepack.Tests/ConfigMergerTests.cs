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
        private static readonly XNamespace AsmV1 = "urn:schemas-microsoft-com:asm.v1";

        [Test]
        public void Process_MovesConfigSectionsToFirstChild()
        {
            var document = Merge(
                "<configuration><startup><supportedRuntime version=\"v4.0\"/></startup></configuration>",
                "<configuration><configSections><section name=\"entityFramework\" type=\"X\"/></configSections><appSettings><add key=\"a\" value=\"b\"/></appSettings></configuration>");

            Assert.That(document.Root.Elements().First().Name.LocalName, Is.EqualTo("configSections"));
            Assert.That(
                document.Root.Element("configSections").Element("section").Attribute("name").Value,
                Is.EqualTo("entityFramework"));
            Assert.That(document.Root.Element("appSettings").Element("add").Attribute("key").Value, Is.EqualTo("a"));
        }

        [Test]
        public void Process_MergesElementsThatFollowAnElementPresentInBothFiles()
        {
            var document = Merge(
                "<configuration><configSections><section name=\"a\" type=\"A\"/></configSections><startup><supportedRuntime version=\"v4.0\"/></startup></configuration>",
                "<configuration><configSections><section name=\"b\" type=\"B\"/></configSections><startup><supportedRuntime version=\"v4.0\"/></startup><appSettings><add key=\"k\" value=\"v\"/></appSettings><b><item/></b></configuration>");

            Assert.That(ChildNames(document.Root), Is.EqualTo(new[] { "configSections", "startup", "appSettings", "b" }));
            Assert.That(
                document.Root.Element("configSections").Elements("section").Select(s => s.Attribute("name").Value),
                Is.EqualTo(new[] { "a", "b" }));
            Assert.That(document.Root.Element("startup").Elements().Count(), Is.EqualTo(1));
            Assert.That(document.Root.Element("appSettings").Element("add").Attribute("key").Value, Is.EqualTo("k"));
            Assert.That(document.Root.Element("b").Element("item"), Is.Not.Null);
        }

        [Test]
        public void Process_MergesChildrenThatFollowAChildPresentInBothFiles()
        {
            var document = Merge(
                "<configuration><appSettings><add key=\"a\" value=\"1\"/><add key=\"b\" value=\"2\"/></appSettings></configuration>",
                "<configuration><appSettings><add key=\"a\" value=\"1\"/><add key=\"c\" value=\"3\"/><add key=\"d\" value=\"4\"/></appSettings></configuration>");

            Assert.That(ChildNames(document.Root), Is.EqualTo(new[] { "appSettings" }));
            Assert.That(
                document.Root.Element("appSettings").Elements("add").Select(a => a.Attribute("key").Value),
                Is.EqualTo(new[] { "a", "b", "c", "d" }));
        }

        [Test]
        public void Process_MergesAllFiles()
        {
            var document = Merge(
                "<configuration><appSettings><add key=\"a\" value=\"1\"/></appSettings></configuration>",
                "<configuration><appSettings><add key=\"a\" value=\"1\"/><add key=\"b\" value=\"2\"/></appSettings><first/></configuration>",
                "<configuration><appSettings><add key=\"b\" value=\"2\"/><add key=\"c\" value=\"3\"/></appSettings><second/></configuration>");

            Assert.That(ChildNames(document.Root), Is.EqualTo(new[] { "appSettings", "first", "second" }));
            Assert.That(
                document.Root.Element("appSettings").Elements("add").Select(a => a.Attribute("key").Value),
                Is.EqualTo(new[] { "a", "b", "c" }));
        }

        [Test]
        public void Process_DoesNotMergeAnElementWithTheSameElementInAnotherSection()
        {
            var document = Merge(
                "<configuration><appSettings><add key=\"a\" value=\"1\"/></appSettings></configuration>",
                "<configuration><other><add key=\"a\" value=\"1\"/></other></configuration>");

            Assert.That(ChildNames(document.Root), Is.EqualTo(new[] { "appSettings", "other" }));
            Assert.That(document.Root.Element("appSettings").Elements("add").Count(), Is.EqualTo(1));
            Assert.That(document.Root.Element("other").Elements("add").Count(), Is.EqualTo(1));
        }

        [Test]
        public void Process_AddsAnElementWithItsContentAndComments()
        {
            var document = Merge(
                "<configuration><startup/></configuration>",
                "<configuration><!-- ignored --><entityFramework><!-- kept --><providers><provider invariantName=\"p\" type=\"T\"/></providers><text>value</text></entityFramework></configuration>");

            var entityFramework = document.Root.Element("entityFramework");
            Assert.That(document.Root.Nodes().OfType<XComment>(), Is.Empty);
            Assert.That(entityFramework.Nodes().OfType<XComment>().Single().Value, Is.EqualTo(" kept "));
            Assert.That(entityFramework.Element("providers").Element("provider").Attribute("type").Value, Is.EqualTo("T"));
            Assert.That(entityFramework.Element("text").Value, Is.EqualTo("value"));
        }

        [Test]
        public void Process_KeepsTheFirstStartupOnly()
        {
            var document = Merge(
                "<configuration><startup><supportedRuntime version=\"v4.0\"/></startup></configuration>",
                "<configuration><startup useLegacyV2RuntimeActivationPolicy=\"true\"><supportedRuntime version=\"v2.0\"/></startup><appSettings/></configuration>");

            Assert.That(ChildNames(document.Root), Is.EqualTo(new[] { "startup", "appSettings" }));
            Assert.That(document.Root.Element("startup").HasAttributes, Is.False);
        }

        [Test]
        public void Process_KeepsAssemblyBindingsSeparateAndRemovesRedirectsOfMergedAssemblies()
        {
            string binding(string name) =>
                "<assemblyBinding xmlns=\"urn:schemas-microsoft-com:asm.v1\"><dependentAssembly>" +
                "<assemblyIdentity name=\"" + name + "\" publicKeyToken=\"b03f5f7f11d50a3a\" culture=\"neutral\"/>" +
                "<bindingRedirect oldVersion=\"0.0.0.0-2.0.0.0\" newVersion=\"2.0.0.0\"/>" +
                "</dependentAssembly></assemblyBinding>";

            var document = Merge(
                new[]
                {
                    "<configuration><runtime>" + binding("External1") + "</runtime></configuration>",
                    "<configuration><runtime>" + binding("External2") + binding("Library") + "</runtime><appSettings/></configuration>"
                },
                mergedAssemblyNames: new[] { "Main", "Library" });

            Assert.That(ChildNames(document.Root), Is.EqualTo(new[] { "runtime", "appSettings" }));

            var bindings = document.Root.Element("runtime").Elements(AsmV1 + "assemblyBinding").ToArray();
            Assert.That(
                bindings.Select(b => b.Element(AsmV1 + "dependentAssembly").Element(AsmV1 + "assemblyIdentity").Attribute("name").Value),
                Is.EqualTo(new[] { "External1", "External2" }));
        }

        private static string[] ChildNames(XElement element)
        {
            return element.Elements().Select(e => e.Name.LocalName).ToArray();
        }

        private static XDocument Merge(params string[] configs)
        {
            return Merge(configs, mergedAssemblyNames: new string[0]);
        }

        // The first config belongs to the primary assembly, the other ones to the libraries.
        private static XDocument Merge(string[] configs, string[] mergedAssemblyNames)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "ilrepack-configmerger-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var assemblyFiles = new List<string>();
                for (int i = 0; i < configs.Length; i++)
                {
                    string assemblyFile = Path.Combine(tempDir, i == 0 ? "Main.exe" : "Library" + i + ".dll");
                    File.WriteAllText(assemblyFile + ".config", configs[i]);
                    assemblyFiles.Add(assemblyFile);
                }

                var mergedAssemblies = mergedAssemblyNames
                    .Select(name => AssemblyDefinition.CreateAssembly(
                        new AssemblyNameDefinition(name, new Version(1, 0)), name, ModuleKind.Dll))
                    .ToList();

                string outputFile = Path.Combine(tempDir, "Merged.exe");
                var logger = new ErrorLogger();
                var repack = new ILRepacking.ILRepack(new RepackOptions { OutputFile = outputFile }, logger)
                {
                    MergedAssemblyFiles = assemblyFiles
                };
                typeof(ILRepacking.ILRepack)
                    .GetProperty("MergedAssemblies", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(repack, mergedAssemblies);

                ConfigMerger.Process(repack);

                Assert.That(logger.Errors, Is.Empty);
                return XDocument.Load(outputFile + ".config");
            }
            finally
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }

        private sealed class ErrorLogger : ILogger
        {
            public List<string> Errors { get; } = new List<string>();
            public bool ShouldLogVerbose { get; set; }
            public void Error(string msg) { Errors.Add(msg); }
            public void Warn(string msg) { }
            public void Info(string msg) { }
            public void Verbose(string msg) { }
        }
    }
}
