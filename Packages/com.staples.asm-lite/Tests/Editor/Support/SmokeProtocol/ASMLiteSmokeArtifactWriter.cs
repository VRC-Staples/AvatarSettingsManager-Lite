using System;
using System.Collections.Generic;

namespace ASMLite.Tests.Editor
{
    internal sealed class ASMLiteSmokeArtifactWriter
    {
        private readonly ASMLiteSmokeSessionPaths _paths;
        private readonly Func<string, string> _makeSessionRelativePath;

        internal ASMLiteSmokeArtifactWriter(ASMLiteSmokeSessionPaths paths, Func<string, string> makeSessionRelativePath)
        {
            _paths = paths ?? throw new InvalidOperationException("Smoke session paths are required.");
            _makeSessionRelativePath = makeSessionRelativePath ?? throw new InvalidOperationException("Session-relative path resolver is required.");
        }

        internal ASMLiteSmokeArtifactReferences GetRunArtifactReferences(int runOrdinal, string suiteId, bool hasFailure)
        {
            return new ASMLiteSmokeArtifactReferences
            {
                resultPath = _makeSessionRelativePath(_paths.GetResultPath(runOrdinal, suiteId)),
                failurePath = hasFailure ? _makeSessionRelativePath(_paths.GetFailurePath(runOrdinal, suiteId)) : string.Empty,
                eventsSlicePath = _makeSessionRelativePath(_paths.GetEventsSlicePath(runOrdinal, suiteId)),
                nunitPath = _makeSessionRelativePath(_paths.GetNUnitPath(runOrdinal, suiteId)),
                debugSummaryPath = string.Empty
            };
        }

        internal void PublishRunArtifacts(
            int runOrdinal,
            IEnumerable<ASMLiteSmokeProtocolEvent> runEvents,
            string nunitXml,
            ASMLiteSmokeRunResultDocument result,
            ASMLiteSmokeFailureDocument failure)
        {
            string suiteId = result.suiteId;
            _paths.CreateRunDirectory(runOrdinal, suiteId);
            ASMLiteSmokeAtomicFileIo.WriteNewAtomically(_paths.GetEventsSlicePath(runOrdinal, suiteId), ASMLiteSmokeProtocol.ToNdjson(runEvents));
            ASMLiteSmokeAtomicFileIo.WriteNewAtomically(_paths.GetNUnitPath(runOrdinal, suiteId), nunitXml);
            if (failure != null)
                ASMLiteSmokeArtifactPaths.WriteFailureDocumentAtomically(_paths.GetFailurePath(runOrdinal, suiteId), failure, true);

            // Readers discover a completed run through result.json.
            ASMLiteSmokeArtifactPaths.WriteResultDocumentAtomically(_paths.GetResultPath(runOrdinal, suiteId), result, true);
        }
    }
}
