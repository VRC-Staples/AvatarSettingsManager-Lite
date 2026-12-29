------------------------------ MODULE Recovery ------------------------------
EXTENDS TLC
CONSTANTS Fault, DeleteUnownedCoveredTree, SkipSharedDirectoryComparison

\* Packages/com.staples.asm-lite/Tests/Editor/Support/SmokeProtocol/
\* ASMLiteSmokeSetupFixtureRecovery.cs (partial ASMLiteSmokeSetupFixtureService).
\* Starts at one retained record, one avatar, one candidate tree, one generated
\* payload and one parent. Inputs are independent and chosen by Init, not pruned.
\* Booleans summarize baseline bytes, scene/selection/covered data comparison,
\* staging, and correspondence; no Unity serialization, IDs, path traversal,
\* callback scheduling, multi-record publication, or filesystem atomicity proof.
\* Each step is a boundary in RestoreAndVerify, not an atomic whole reset.
\* ASMLiteSmokeSetupFixtureService.cs: Reset delegates to RestoreAndVerify.

VARIABLES treeCase, parentCase, lane, s
vars == <<treeCase, parentCase, lane, s>>

TreeCases == {"none", "owned", "gone", "unrecorded", "movedParent",
              "movedScene", "changed", "orphan", "coveredLive", "coveredMissing",
              "coveredPartial", "coveredOwned", "lookalike"}
ParentCases == {"sharedIntact", "sharedMetaChanged", "sharedDirectoryMissing",
                "newEmptyAfterPayload", "newWithForeignChild"}
Lanes == {"normal", "callback", "ownerMoved", "fileFailure", "saveFailure",
          "mutationGap", "restorationGap", "repairGap", "incomplete", "corrupt"}

CoveredMissing == treeCase \in {"coveredMissing", "coveredOwned", "lookalike"}
Covered == CoveredMissing \/ treeCase \in {"coveredLive", "coveredPartial"}
Shared == parentCase \in {"sharedIntact", "sharedMetaChanged", "sharedDirectoryMissing"}
InitialEditor ==
    [tree |-> CASE treeCase = "coveredMissing" -> "none"
                [] treeCase = "coveredOwned" -> "owned" [] OTHER -> treeCase,
     covered |-> ~CoveredMissing /\ treeCase # "coveredPartial",
     payload |-> FALSE, scene |-> FALSE, stage |-> FALSE,
     parent |-> parentCase # "sharedDirectoryMissing",
     meta |-> CASE parentCase = "sharedMetaChanged" -> "changed"
                [] Shared -> "baseline" [] OTHER -> "created",
     foreignChild |-> parentCase = "newWithForeignChild"]
RecordValid == lane \notin {"incomplete", "corrupt"}

Init ==
    /\ treeCase \in TreeCases /\ parentCase \in ParentCases /\ lane \in Lanes
    /\ s = [step |-> "pending", editor |-> InitialEditor, coldView |-> InitialEditor,
            cold |-> FALSE, map |-> "capture", proof |-> "none", admitted |-> FALSE,
            rejected |-> "none", retried |-> FALSE, coldBlocked |-> FALSE,
            manualTried |-> FALSE, localDelete |-> FALSE]

EnterCold == [s EXCEPT !.step = "admission", !.cold = TRUE, !.coldView = s.editor]
Reject(at) == [s EXCEPT !.step = "latched", !.rejected = at]

Dispatch ==
    /\ s.step = "pending"
    /\ s' = IF lane \in {"mutationGap", "repairGap", "incomplete", "corrupt"}
            THEN EnterCold ELSE [s EXCEPT !.step = "preflight"]

\* CaptureParent/CaptureFile: existing parent metadata is comparison-only.
\* RequireRecoverableComponentTrees checks the original (intact or wholly gone)
\* and any replacement. A fixture creation record binds avatar, scene and exact
\* members. "changed" means membership, not serialized fields.
TreeAdmissible ==
    s.editor.tree \in {"none", "owned", "gone", "coveredLive"}
    \/ (Fault /\ s.editor.tree = "unrecorded")
    \/ (DeleteUnownedCoveredTree /\ s.editor.tree = "lookalike")

Preflight ==
    /\ s.step = "preflight"
    /\ s' = IF RecordValid /\ (~Shared \/ (s.editor.parent /\ s.editor.meta = "baseline"))
                 /\ TreeAdmissible
            THEN [s EXCEPT !.step = "pipeline"] ELSE Reject("preflight")

PipelineBoundary ==
    /\ s.step = "pipeline"
    /\ s' = [s EXCEPT !.step = "trees",
                 !.editor.tree = IF lane = "callback" /\ s.editor.tree = "owned"
                                 THEN "changed" ELSE s.editor.tree]

\* The identity check runs again after RestorePipelineAbsence. Fault admits an
\* unrecorded subtree on an originally absent avatar. DeleteUnownedCoveredTree
\* admits an unrecorded shipped-prefab substitute while the original is gone.
\* Neither branch may delete a partially live original.
DeleteTree == s.editor.tree = "owned"
              \/ (Fault /\ s.editor.tree = "unrecorded")
              \/ (DeleteUnownedCoveredTree /\ s.editor.tree = "lookalike")
RestoreTrees ==
    /\ s.step = "trees"
    /\ s' = IF ~TreeAdmissible THEN Reject("recheck") ELSE
                [s EXCEPT !.step = "files", !.localDelete = DeleteTree,
                    !.editor.tree = IF DeleteTree THEN "none" ELSE s.editor.tree,
                    !.editor.covered = TRUE, !.editor.stage = CoveredMissing]

\* RestoreFiles checks current generated owner before replacing captured paths.
\* Faults/cuts leave earlier successful writes in place. For a formerly absent
\* parent, its .meta sorts ahead of the directory; retain both if nonempty.
RestorePayload ==
    /\ s.step = "files"
    /\ s' = IF lane = "ownerMoved" THEN Reject("owner") ELSE
                [s EXCEPT !.step = "parentMeta", !.editor.payload = TRUE]

RestoreParentMeta ==
    /\ s.step = "parentMeta"
    /\ s' = IF lane = "fileFailure" THEN Reject("files") ELSE
                [s EXCEPT !.step = "parentDir",
                    !.editor.meta = IF Shared \/ s.editor.foreignChild
                                    THEN s.editor.meta ELSE "absent"]

RestoreParentDir ==
    /\ s.step = "parentDir"
    /\ s' = [s EXCEPT !.step = "map", !.editor.parent = Shared \/ s.editor.foreignChild]

\* PublishCorrespondenceAndSave writes correspondence before target save and
\* owned staging removal. "scene" includes subsequent scene setup and selection.
PublishMap == s.step = "map" /\ s' = [s EXCEPT !.step = "save", !.map = "restored"]
SaveAndRestoreSetup ==
    /\ s.step = "save"
    /\ s' = IF lane = "saveFailure" THEN Reject("save") ELSE
                [s EXCEPT !.step = "liveCompare", !.editor.scene = TRUE, !.editor.stage = FALSE]

\* CompareBaseline/LoadCorrespondence check more than validity of the retained map:
\* create-time IDs must no longer resolve, and the avatar must lack ASM-Lite.
\* "movedScene" is the case where IDs change AND the tree is outside that avatar;
\* the old-ID/absence tests do not discover its new location on a cold check.
\* Both live and manual comparison require the originally shared directory and
\* unchanged metadata. SkipSharedDirectoryComparison models comparing only .meta.
MapResolves == s.map = "restored" \/ ~CoveredMissing
CreatedIdsAbsent == s.editor.tree \notin {"owned", "changed", "movedParent", "orphan"}
ComponentAbsent == Covered \/ s.editor.tree \notin {"owned", "changed", "unrecorded"}
ParentMatches == IF Shared THEN s.editor.meta = "baseline" /\ (s.editor.parent \/ SkipSharedDirectoryComparison)
                           ELSE ~s.editor.parent /\ s.editor.meta = "absent"
Matches == RecordValid /\ MapResolves /\ s.editor.scene /\ s.editor.payload
           /\ s.editor.covered /\ ParentMatches /\ CreatedIdsAbsent /\ ComponentAbsent
           /\ ~s.editor.stage

CompareLive ==
    /\ s.step = "liveCompare"
    /\ s' = IF ~Matches THEN Reject("compare") ELSE
            IF lane = "restorationGap" THEN EnterCold ELSE
                [s EXCEPT !.step = "finish", !.proof = "live"]

\* A failed same-service reset is latched; this models one refused retry followed
\* by a cold process. No automatic restoration is admitted in that process.
RetryLatched ==
    /\ s.step = "latched"
    /\ s' = [EnterCold EXCEPT !.retried = TRUE]

\* CheckRecoveryAdmission and no-baseline Reset inspect the retained proof; they
\* do not compare the editor or invoke restoration. No staging may remain.
Admissible == RecordValid /\ s.proof # "none" /\ ~s.editor.stage
ColdAdmission ==
    /\ s.step = "admission"
    /\ s' = [s EXCEPT !.step = "emptyReset", !.coldBlocked = ~Admissible]
ColdEmptyReset ==
    /\ s.step = "emptyReset"
    /\ s' = [s EXCEPT !.step = IF lane = "repairGap" THEN "operator" ELSE "manual",
                     !.admitted = Admissible]

\* The operator (not the verifier) makes a bounded repair: fixes visible fixture
\* deltas, without removing unrelated children, moving shared metadata, locating
\* a moved-scene tree, or fabricating correspondence for a lost covered root.
OperatorRepair ==
    LET repaired == [s.editor EXCEPT !.scene = TRUE, !.payload = TRUE, !.stage = FALSE,
                       !.tree = IF s.editor.tree = "movedScene" THEN "movedScene" ELSE "none",
                       !.parent = (Shared /\ s.editor.parent) \/ s.editor.foreignChild,
                       !.meta = IF Shared \/ s.editor.foreignChild THEN s.editor.meta ELSE "absent"]
    IN /\ s.step = "operator"
       /\ s' = [s EXCEPT !.step = "manual", !.editor = repaired, !.coldView = repaired]

\* VerifyRepairedFixtureBaseline: failure writes nothing; success can publish
\* canonical correspondence and the receipt. "retained" is the capture-map copy.
CompareCold ==
    /\ s.step = "manual"
    /\ s' = [s EXCEPT !.step = "finish", !.manualTried = TRUE,
              !.proof = IF Matches THEN "manual" ELSE "none",
              !.map = IF Matches /\ s.map = "capture" THEN "retained" ELSE s.map]

Finish == s.step = "finish" /\ s' = [s EXCEPT !.step = "done", !.admitted = Admissible]
Reobserve == s.step = "done" /\ UNCHANGED s  \* Repeat read-only admission of settled inputs.

Next ==
    /\ UNCHANGED <<treeCase, parentCase, lane>>
    /\ \/ Dispatch \/ Preflight \/ PipelineBoundary \/ RestoreTrees \/ RestorePayload
       \/ RestoreParentMeta \/ RestoreParentDir \/ PublishMap \/ SaveAndRestoreSetup
       \/ CompareLive \/ RetryLatched \/ ColdAdmission \/ ColdEmptyReset
       \/ OperatorRepair \/ CompareCold \/ Finish \/ Reobserve

Spec == Init /\ [][Next]_vars /\ WF_vars(Next)

AbsentTreeDeletionRequiresOwnership ==
    (~Covered /\ s.localDelete) => (treeCase = "owned" /\ lane # "callback")

SharedAndForeignParentPreserved ==
    /\ Shared => (s.editor.meta = InitialEditor.meta /\ s.editor.parent = InitialEditor.parent)
    /\ InitialEditor.foreignChild => (s.editor.foreignChild /\ s.editor.parent /\ s.editor.meta = "created")

\* The recheck protects trees and payload only. Pipeline removal can precede it.
PreflightAndTreeRefusal ==
    /\ (s.step = "latched" /\ s.rejected = "preflight") => s.editor = InitialEditor
    /\ s.rejected = "recheck" => (~s.localDelete /\ ~s.editor.payload)

ColdChecksDoNotEdit == s.cold => s.editor = s.coldView
\* Historical comparison at receipt issuance, not ongoing freshness. There is
\* no subsequent operator edit between issuance and admission in this model.
ClearanceRequiresMatch == s.proof # "none" => Matches
AdmissionRequiresReceipt == s.admitted => Admissible
NoEmptyResetBypass == (s.cold /\ ~s.manualTried) => (~s.admitted /\ s.proof = "none")

AllTreeDeletionRequiresOwnership ==
    s.localDelete => (treeCase \in {"owned", "coveredOwned"} /\ lane # "callback")
SharedDirectoryPresent == (Shared /\ s.admitted) => s.editor.parent

UsefulProgress ==
    /\ <>(s.step = "done")
    /\ (treeCase = "owned" /\ parentCase = "newEmptyAfterPayload" /\ lane = "normal") =>
       <>(s.admitted /\ s.localDelete /\ ~s.editor.parent /\ s.proof = "live")
    /\ (treeCase = "owned" /\ parentCase = "sharedIntact" /\ lane = "fileFailure") =>
       <>(s.step = "done" /\ s.retried /\ s.localDelete /\ s.editor.payload /\ ~s.admitted)
    /\ (treeCase = "coveredMissing" /\ parentCase = "sharedIntact" /\ lane = "saveFailure") =>
       <>(s.step = "done" /\ s.map = "restored" /\ s.editor.stage /\ ~s.admitted)
    /\ (treeCase = "coveredOwned" /\ parentCase = "sharedIntact" /\ lane = "normal") =>
       <>(s.admitted /\ s.localDelete /\ s.editor.covered /\ s.proof = "live")
    /\ (treeCase = "owned" /\ parentCase = "sharedIntact" /\ lane = "restorationGap") =>
       <>(s.coldBlocked /\ s.proof = "manual" /\ s.admitted)
    /\ (treeCase = "owned" /\ parentCase = "sharedIntact" /\ lane = "mutationGap") =>
       <>(s.step = "done" /\ s.coldBlocked /\ s.manualTried /\ ~s.admitted)
=============================================================================
