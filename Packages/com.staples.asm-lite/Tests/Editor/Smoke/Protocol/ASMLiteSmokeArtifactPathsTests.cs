using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace ASMLite.Tests.Editor
{
    [TestFixture]
    [Category("Smoke")]
    [Category("Headless")]
    public class ASMLiteSmokeArtifactPathsTests
    {
        [Test]
        public void SessionLayout_PathsFollowCanonicalContract()
        {
            string sessionRoot = Path.Combine(Path.GetTempPath(), "asmlite-smoke-artifacts", Guid.NewGuid().ToString("N"));
            var sessionPaths = ASMLiteSmokeArtifactPaths.FromSessionRoot(sessionRoot);

            sessionPaths.EnsureSessionLayout();

            Assert.That(Directory.Exists(sessionPaths.CommandsDirectoryPath), Is.True);
            Assert.That(Directory.Exists(sessionPaths.EventsDirectoryPath), Is.True);
            Assert.That(Directory.Exists(sessionPaths.RunsDirectoryPath), Is.True);
            Assert.That(Path.GetFileName(sessionPaths.SessionMetadataPath), Is.EqualTo("session.json"));
            Assert.That(Path.GetFileName(sessionPaths.CatalogSnapshotPath), Is.EqualTo("suite-catalog.snapshot.json"));
            Assert.That(Path.GetFileName(sessionPaths.EventsLogPath), Is.EqualTo("events.ndjson"));
            Assert.That(Path.GetFileName(sessionPaths.HostStatePath), Is.EqualTo("host-state.json"));
        }

        [Test]
        public void Naming_IsLexicallySortableAsciiAndWindowsSafe()
        {
            string sessionRoot = Path.Combine(Path.GetTempPath(), "asmlite-smoke-artifacts", Guid.NewGuid().ToString("N"));
            var sessionPaths = ASMLiteSmokeArtifactPaths.FromSessionRoot(sessionRoot);

            string commandA = sessionPaths.BuildCommandFileName(2, "run-suite", "cmd_000002_run-suite");
            string commandB = sessionPaths.BuildCommandFileName(11, "run-suite", "cmd_000011_run-suite");
            Assert.That(string.CompareOrdinal(commandA, commandB), Is.LessThan(0));

            string runDirA = sessionPaths.BuildRunDirectoryName(2, "lifecycle-roundtrip");
            string runDirB = sessionPaths.BuildRunDirectoryName(11, "playmode-runtime-validation");
            Assert.That(string.CompareOrdinal(runDirA, runDirB), Is.LessThan(0));

            ASMLiteSmokeSessionPaths.ValidatePortablePathSegment(commandA, nameof(commandA));
            ASMLiteSmokeSessionPaths.ValidatePortablePathSegment(commandB, nameof(commandB));
            ASMLiteSmokeSessionPaths.ValidatePortablePathSegment(runDirA, nameof(runDirA));
            ASMLiteSmokeSessionPaths.ValidatePortablePathSegment(runDirB, nameof(runDirB));
        }

        [Test]
        public void ResultAndFailureFixtures_KeepRelativeArtifactsUnderSessionRoot()
        {
            var resultDocument = ASMLiteSmokeArtifactPaths.LoadResultFixture("result.sample.json");
            var failureDocument = ASMLiteSmokeArtifactPaths.LoadFailureFixture("failure.sample.json");
            var eventsSlice = ASMLiteSmokeProtocol.LoadEventFixture("events.slice.sample.ndjson");

            Assert.That(eventsSlice.Length, Is.GreaterThan(0));
            Assert.That(eventsSlice.First().eventSeq, Is.EqualTo(12));

            string sessionRoot = Path.Combine(Path.GetTempPath(), "asmlite-smoke-artifacts", Guid.NewGuid().ToString("N"));
            var sessionPaths = ASMLiteSmokeArtifactPaths.FromSessionRoot(sessionRoot);
            sessionPaths.EnsureSessionLayout();

            string resultSlicePath = sessionPaths.ResolveSessionRelativePath(resultDocument.artifactPaths.eventsSlicePath, "result.artifactPaths.eventsSlicePath");
            string failureSlicePath = sessionPaths.ResolveSessionRelativePath(failureDocument.artifactPaths.eventsSlicePath, "failure.artifactPaths.eventsSlicePath");

            string rootWithSeparator = sessionPaths.SessionRootPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? sessionPaths.SessionRootPath
                : sessionPaths.SessionRootPath + Path.DirectorySeparatorChar;
            Assert.That(resultSlicePath.StartsWith(rootWithSeparator, StringComparison.Ordinal), Is.True);
            Assert.That(failureSlicePath.StartsWith(rootWithSeparator, StringComparison.Ordinal), Is.True);

            try
            {
                var writer = new ASMLiteSmokeArtifactWriter(sessionPaths, path => Path.GetRelativePath(sessionRoot, path));
                string suiteId = failureDocument.suiteId;
                const string nunitXml = "<test-run result=\"Failed\" />";
                string stackTrace = failureDocument.stackTrace;
                resultDocument.result = "failed";
                resultDocument.runId = failureDocument.runId;
                resultDocument.suiteId = suiteId;
                resultDocument.suiteLabel = failureDocument.suiteLabel;
                resultDocument.artifactPaths = failureDocument.artifactPaths = writer.GetRunArtifactReferences(1, suiteId, hasFailure: true);

                // A failed evidence write must not expose result.json.
                failureDocument.stackTrace = string.Empty;
                var error = Assert.Throws<InvalidOperationException>(() =>
                    writer.PublishRunArtifacts(1, eventsSlice, nunitXml, resultDocument, failureDocument));
                Assert.That(error.Message, Does.Contain("stackTrace"));
                Assert.That(File.Exists(sessionPaths.GetResultPath(1, suiteId)), Is.False);
                Assert.That(File.Exists(sessionPaths.GetEventsSlicePath(1, suiteId)), Is.True);
                Assert.That(sessionPaths.GetLastOccupiedRunOrdinal(), Is.EqualTo(1));

                failureDocument.stackTrace = stackTrace;
                Assert.Throws<IOException>(() => writer.PublishRunArtifacts(1, eventsSlice, nunitXml, resultDocument, failureDocument));
                Assert.That(File.Exists(sessionPaths.GetResultPath(1, suiteId)), Is.False);

                Directory.CreateDirectory(sessionPaths.GetRunDirectoryPath(2, suiteId));
                Assert.Throws<IOException>(() => sessionPaths.CreateRunDirectory(2, suiteId));
                Assert.That(Directory.GetFileSystemEntries(sessionPaths.GetRunDirectoryPath(2, suiteId)), Is.Empty);

                resultDocument.artifactPaths = failureDocument.artifactPaths = writer.GetRunArtifactReferences(3, suiteId, hasFailure: true);
                writer.PublishRunArtifacts(3, eventsSlice, nunitXml, resultDocument, failureDocument);
                string resultPath = sessionPaths.GetResultPath(3, suiteId);
                string completedResult = File.ReadAllText(resultPath);
                var published = ASMLiteSmokeArtifactPaths.LoadResultFromJson(completedResult);
                string failurePath = sessionPaths.ResolveSessionRelativePath(published.artifactPaths.failurePath, "failurePath");
                Assert.That(ASMLiteSmokeArtifactPaths.LoadFailureFromJson(File.ReadAllText(failurePath)).runId, Is.EqualTo(published.runId));

                Assert.Throws<IOException>(() => ASMLiteSmokeAtomicFileIo.WriteNewAtomically(resultPath, "{}"));
                Assert.That(File.ReadAllText(resultPath), Is.EqualTo(completedResult));
            }
            finally
            {
                Directory.Delete(sessionRoot, recursive: true);
            }
        }
    }
}
