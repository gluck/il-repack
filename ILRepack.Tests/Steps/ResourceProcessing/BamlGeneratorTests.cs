using Confuser.Renamer.BAML;
using ILRepack.Tests.Utils;
using ILRepacking;
using ILRepacking.Steps.ResourceProcessing;
using Mono.Cecil;
using Moq;
using NUnit.Framework;
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Application = System.Windows.Application;

namespace ILRepack.Tests.Steps.ResourceProcessing
{
    [TestFixture]
    internal class BamlGeneratorTests
    {
        private static readonly string[] TargetAssemblyReferences =
        {
            "WindowsBase, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35",
            "PresentationCore, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35",
            "PresentationFramework, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35"
        };

        [Test]
        public void GenerateThemesGenericXaml_GivenIncludedXamlFiles_GeneratesSameBamlAsSample()
        {
            var expectedBamlDocument = GetResourceBamlDocument("Sample.xaml");
            ReplaceAssemblyInfos(expectedBamlDocument, TargetAssemblyReferences);
            var bamlGenerator = CreateBamlGenerator();

            var actualBamlDocument = bamlGenerator.GenerateThemesGenericXaml(new[]
            {
                "ButtonStyles.xaml",
                "TextBlockStyles.xaml"
            });

            AssertDocumentsAreEquivalent(actualBamlDocument, expectedBamlDocument);
        }

        // The sample is compiled for the target framework of this test project. The markup compiler
        // of that framework determines which assemblies are listed in the BAML and in which order
        // (for .NET the list also has System.Windows.Controls.Ribbon). The generator lists the
        // references of the target assembly, so the assembly records of the sample are replaced
        // with these references before the comparison.
        private static void ReplaceAssemblyInfos(BamlDocument document, string[] assemblyFullNames)
        {
            int index = document.FindIndex(record => record is AssemblyInfoRecord);
            document.RemoveAll(record => record is AssemblyInfoRecord);

            var assemblyInfos = assemblyFullNames
                .Select((name, id) => new AssemblyInfoRecord { AssemblyFullName = name, AssemblyId = (ushort)id })
                .ToList();
            document.InsertRange(index, assemblyInfos);

            foreach (var xmlns in document.OfType<XmlnsPropertyRecord>())
            {
                xmlns.AssemblyIds = assemblyInfos.Select(info => info.AssemblyId).ToArray();
            }
        }

        [Test]
        public void AddMergedDictionaries_GivenExistingGenericXamlThatIsNotAResourceDictionary_LogsErrorAndReturnsSameBaml()
        {
            var initialDocument = GetResourceBamlDocument("NonResourceDictionary.xaml");
            var modifiedDocument = GetResourceBamlDocument("NonResourceDictionary.xaml");
            var logger = new Mock<ILogger>();
            var bamlGenerator = CreateBamlGenerator(logger.Object);

            bamlGenerator.AddMergedDictionaries(modifiedDocument, new[]
            {
                "ButtonStyles.xaml",
                "TextBlockStyles.xaml"
            });

            Assert.That(modifiedDocument, new BamlDocumentMatcher(initialDocument));
            logger.Verify(l => l.Error("Existing 'Themes/generic.xaml' in ClassLibrary is *not* a ResourceDictionary. " +
                                       "This will prevent proper WPF application merging."));
        }

        public static IEnumerable GetExistingGenericXamlTestCases()
        {
            string[] testCases =
            {
                "EmptyResourceDictionary",
                "NonExistingMergedDictionaries",
                "ExistingMergedDictionaries"
            };

            return testCases.Select(testCase =>
                new TestCaseData(testCase + "/Start.xaml", testCase + "/End.xaml"));
        }

        [Test]
        [TestCaseSource(nameof(GetExistingGenericXamlTestCases))]
        public void AddMergedDictionaries_GivenExistingGenericXaml_CreatesExpectedXaml(
            string startingGenericXaml, string endResultGenericXaml)
        {
            var initialBamlDocument = GetResourceBamlDocument(startingGenericXaml);
            var bamlGenerator = CreateBamlGenerator();

            bamlGenerator.AddMergedDictionaries(initialBamlDocument, new[]
            {
                "ButtonStyles.xaml",
                "TextBlockStyles.xaml"
            });

            var expectedBamlDocument = GetResourceBamlDocument(endResultGenericXaml);
            AssertDocumentsAreEquivalent(initialBamlDocument, expectedBamlDocument);
        }

        private static void AssertDocumentsAreEquivalent(BamlDocument actualDocument, BamlDocument expectedBamlDocument)
        {
            Assert.That(actualDocument, new BamlDocumentMatcher(expectedBamlDocument));

            // Verify that we can parse the generated document
            byte[] actualDocumentBytes = BamlUtils.ToResourceBytes(actualDocument);

            BamlDocument newDocument = BamlUtils.FromResourceBytes(actualDocumentBytes);
            Assert.That(newDocument, new BamlDocumentMatcher(expectedBamlDocument));
        }

        private static BamlDocument GetResourceBamlDocument(string filename)
        {
            typeof(Application)
                .GetField("_resourceAssembly", BindingFlags.NonPublic | BindingFlags.Static)
                .SetValue(null, Assembly.GetExecutingAssembly());

            var streamInfo = Application.GetResourceStream(new Uri("/Resources/BamlGeneration/GenericXaml/" + filename, UriKind.Relative));
            var expectedBamlDocument = BamlReader.ReadDocument(streamInfo.Stream);

            return expectedBamlDocument;
        }

        private BamlGenerator CreateBamlGenerator(ILogger logger = null)
        {
            var mainAssembly = AssemblyDefinition.CreateAssembly(
                new AssemblyNameDefinition("ClassLibrary", Version.Parse("1.0")),
                "ClassLibrary", ModuleKind.Dll);

            var references = new Mono.Collections.Generic.Collection<AssemblyNameReference>();
            foreach (string reference in TargetAssemblyReferences)
            {
                references.Add(AssemblyNameReference.Parse(reference));
            }

            return new BamlGenerator(logger ?? Mock.Of<ILogger>(), references, mainAssembly);
        }
    }
}
