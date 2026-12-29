------------------------------- MODULE Delivery -------------------------------
EXTENDS Naturals

(* Source paths below are relative to Packages/com.staples.asm-lite/Editor/.
   ASMLiteLifecycleTransactionService.cs: ExecuteVendorizeAndDetach,
   ExecuteDirectDelivery, VendorizeAttached/Complete, FailAttachedVendorizeAndRollback,
   FailDetachAndRollback and CompleteAttachedVendorizeWithPackageOutputRestore.
   PendingVendorize transfers two independent rollback handles to the outer caller.
   ASMLiteGeneratedAssetBuildTransaction.cs: Execute; ASMLiteBuilder.cs:
   BuildForLifecycle selects a new WorkingAssets graph before the delivery copy.
   ASMLiteGeneratedAssetMirrorService.cs: StageVendorizedMirror,
   RetargetAvatarGeneratedAssets, RollbackVendorizedMirror/RestoreFolderFromBackup,
   FinalizeVendorizedMirror. Copy gives a new identity; moving a folder preserves it.
   ASMLiteDirectDeliveryTransaction.cs: Execute; ASMLiteBuilder.cs:
   TryDetachToDirectDelivery/PopulateExpressionMenu inject menu, FX and parameters
   in that order. ASMLiteDirectDeliveryRollbackSnapshot.cs: Capture/TryRestore
   covers descriptor roots, reachable menus, base layers and generated menu writes.
   ASMLiteFullControllerWiring.cs: TryRestoreLiveFullControllerReferenceSnapshot
   loads the captured GUIDs after the rollback moves. ASMLiteLifecycleVerification.cs:
   VerifyAttachedVendorizeState, VerifyDirectDeliveryState and
   VerifyAttachedStateAfterDetachRollback. ASMLiteInstallationState.cs: Resolve
   classifies descriptor-only state by vendorized references, then runtime markers.
   ASMLiteWindow.cs: DetachAsmLite
   destroys the prefab only after a successful result; the transaction does not.

   One synchronous invocation: six starting layouts, two folders, one submenu
   link and one representative non-FX base-layer reference. w0/d0 and w1/d1 mean
   distinct generated graph identities, not paths. Prefix counts represent ordered
   menu/FX/parameter writes and representative partial restores, not serialized
   bytes. Capture and disposal succeed, inputs have stable owner/object identities,
   and initial FullController capture succeeds. Preflight can reject without writes.
   Stage copy/local repair and repeated package-output restores are coalesced;
   package restore errors mark package state unconfirmed, not necessarily changed.
   Folder rollback errors can leave the new target or remove it before a failed move;
   no concurrent edits, arbitrary AssetDatabase corruption, retries or Unity execution.
   Verification abstracts content checks, observed references and classification.
   No detached reattach operation or Unity serialization is modeled. *)

CONSTANTS Fault, SkipVendorizedRestore, SkipWorkingRestore, SkipReferenceCheck
VARIABLES layout, s
vars == <<layout, s>>

Layouts == {"fresh", "working", "workingAndMirror", "mixed", "vendorized", "plainWorking"}
Absent == "absent"
Graphs == {"working", "delivery"}
OldIds == {"w0", "d0"}
Vendorized == layout = "vendorized"
OriginalMode == IF Vendorized THEN "vendorized" ELSE "package"
OldWorking == IF layout = "fresh" THEN Absent ELSE "w0"
OldDelivery == IF layout \in {"workingAndMirror", "mixed", "vendorized"} THEN "d0" ELSE Absent
Before(g) == IF g = "working" THEN OldWorking ELSE OldDelivery
OriginalLive == IF Vendorized THEN "d0" ELSE IF OldWorking = Absent THEN "pkg" ELSE "w0"
InPlace == Vendorized \/ layout = "plainWorking"
\* A non-FX layer can keep a GUID to the old delivery mirror through its move
\* to backup. Neither package nor working prefix retargeting selects that GUID.
LinksTo(g) == <<g, IF layout = "mixed" THEN "d0" ELSE g>>
OriginalLinks == IF InPlace THEN <<"none", "avatar">> ELSE LinksTo(OriginalLive)
Selected == IF InPlace THEN OriginalLive ELSE "d1"

Init ==
    /\ layout \in Layouts
    /\ s = [pc |-> "preflight", targets |-> [g \in Graphs |-> Before(g)], saved |-> {},
            mode |-> OriginalMode, live |-> OriginalLive, links |-> OriginalLinks,
            payload |-> 0, menuEdit |-> FALSE, package |-> "baseline",
            claim |-> "none", recoveryError |-> FALSE, verified |-> FALSE,
            attached |-> TRUE, result |-> "running"]

Preflight ==
    /\ s.pc = "preflight"
    /\ \/ s' = [s EXCEPT !.pc = "done", !.result = "rejected"]
       \/ s' = [s EXCEPT !.pc = IF InPlace THEN "populate" ELSE "build"]

Build ==
    /\ s.pc = "build"
    /\ \/ s' = [s EXCEPT !.pc = "packageRollback", !.claim = "rejected"]
       \/ \E p \in {"selectWorking", "rollbackWorking"}:
            s' = [s EXCEPT !.pc = p, !.targets.working = "w1",
                    !.saved = @ \cup (OldIds \cap {OldWorking}),
                    !.claim = IF p = "rollbackWorking" THEN "rejected" ELSE "none"]

SelectWorking ==
    /\ s.pc = "selectWorking"
    /\ \/ s' = [s EXCEPT !.pc = "stageDelivery", !.links = LinksTo("w1"), !.live = "w1"]
       \/ \E links \in {s.links, <<"w1", s.links[2]>>}:
            s' = [s EXCEPT !.pc = "rollbackWorking", !.links = links, !.claim = "rejected"]

StageDelivery ==
    /\ s.pc = "stageDelivery"
    /\ \/ s' = [s EXCEPT !.pc = "rollbackWorking", !.claim = "rejected"]
       \/ \E p \in {"selectDelivery", "rollbackDelivery"}:
            s' = [s EXCEPT !.pc = p, !.targets.delivery = "d1",
                    !.saved = @ \cup (OldIds \cap {OldDelivery}),
                    !.claim = IF p = "rollbackDelivery" THEN "restored" ELSE "none"]

SelectDelivery ==
    /\ s.pc = "selectDelivery"
    /\ \/ s' = [s EXCEPT !.pc = "verifyAttached", !.links = LinksTo("d1"),
                          !.live = "d1", !.mode = "vendorized"]
       \/ \E observed \in {<<s.links, "w1">>, <<<<"d1", s.links[2]>>, "w1">>,
                             <<LinksTo("d1"), "w1">>, <<LinksTo("d1"), "d1">>}:
            s' = [s EXCEPT !.pc = "childUnbind", !.links = observed[1], !.live = observed[2],
                          !.claim = "restored"]

AttachedReady == s.mode = "vendorized" /\ s.targets.delivery = "d1" /\ s.live = "d1"
                 /\ s.links[1] # "pkg" /\ s.links[2] # "pkg"
VerifyAttached ==
    /\ s.pc = "verifyAttached"
    /\ \/ s' = [s EXCEPT !.pc = "childUnbind", !.claim = "restored"]
       \/ /\ AttachedReady
          /\ s' = [s EXCEPT !.pc = "packageRestore"]

PackageRestoreAndHandoff ==
    /\ s.pc = "packageRestore"
    /\ \/ s' = [s EXCEPT !.pc = "childUnbind", !.claim = "restored", !.package = "unconfirmed"]
       \/ s' = [s EXCEPT !.pc = "childUnbind", !.claim = "restored"]  \* post-reimport verify
       \/ /\ AttachedReady
          /\ s' = [s EXCEPT !.pc = "populate", !.package = "baseline",
                       \* Mutant: attached vendorize finalized the delivery backup before detach.
                       !.saved = IF Fault THEN @ \ {OldDelivery} ELSE @]

ChildUnbind ==
    /\ s.pc = "childUnbind"
    /\ \/ s' = [s EXCEPT !.pc = "rollbackDelivery", !.mode = "package",
                          !.links = LinksTo("pkg")]
       \/ s' = [s EXCEPT !.pc = "rollbackDelivery", !.mode = "package", !.recoveryError = TRUE]
       \/ s' = [s EXCEPT !.pc = "rollbackWorking", !.recoveryError = TRUE]

(* A missing nonempty BackupPath is an error before deleting the replacement.
   Failure after target deletion never discards the backup. Both outer mirror
   calls run even if the delivery call reports failure. A child working error
   instead skips that child's descriptor/live restores (Complete early return). *)
RestoreFolder(g, next, onError) ==
    LET old == Before(g) IN
       \/ /\ (old = Absent \/ old \in s.saved)
          /\ s' = [s EXCEPT !.pc = next, !.targets[g] = old, !.saved = @ \ {old}]
       \/ \E remain \in IF old = Absent \/ old \in s.saved THEN {s.targets[g], Absent}
                        ELSE {s.targets[g]}:
            s' = [s EXCEPT !.pc = onError, !.targets[g] = remain, !.recoveryError = TRUE]

RollbackDelivery ==
    /\ s.pc \in {"rollbackDelivery", "outerDelivery"}
    /\ LET next == IF s.pc = "outerDelivery" THEN "outerWorking" ELSE "rollbackWorking"
       IN RestoreFolder("delivery", next, next)

RollbackWorking ==
    \/ /\ s.pc = "rollbackWorking"
       /\ RestoreFolder("working", "childDescriptor", "packageRollback")
    \/ /\ s.pc = "outerWorking"
       /\ RestoreFolder("working", "outerDescriptor", "outerDescriptor")

(* The inner snapshot sees the selected graph, not the pre-vendorize baseline.
   For already-vendorized inputs, the descriptor can have only avatar-authored
   assets. The live generated root is reached by FullController, not the descriptor.
   PopulateExpressionMenu explicitly captures its targets before the label edit. *)
InnerLinks == IF InPlace THEN OriginalLinks ELSE LinksTo("d1")
Populate ==
    /\ s.pc = "populate"
    /\ \E changed \in IF InPlace THEN BOOLEAN ELSE {FALSE}:
         \E p \in {"inject", "innerRestore"}:
            s' = [s EXCEPT !.pc = p, !.menuEdit = changed]

Inject ==
    /\ s.pc = "inject"
    /\ \/ /\ s.payload < 3
          /\ s' = [s EXCEPT !.payload = @ + 1, !.links[1] = Selected]
       \/ s' = [s EXCEPT !.pc = "innerRestore"]
       \/ /\ s.payload = 3
          /\ s' = [s EXCEPT !.pc = "verifyDelivery"]

DeliveryReady == s.payload = 3 /\ s.links[1] = Selected /\
    (IF layout = "plainWorking" THEN s.targets.working ELSE s.targets.delivery) = Selected
VerifyDelivery ==
    /\ s.pc = "verifyDelivery"
    /\ \/ s' = [s EXCEPT !.pc = "innerRestore"]  \* retarget/verify rejects or throws
       \/ /\ DeliveryReady
          /\ (SkipReferenceCheck \/ s.links[2] \notin s.saved)
          /\ s' = [s EXCEPT !.verified = TRUE, !.pc = IF InPlace THEN "pass" ELSE "cleanDelivery"]
       \* An external edge discovered after inner verification blocks batch commit.
       \/ /\ ~InPlace /\ DeliveryReady /\ s.links[2] \in s.saved
          /\ s' = [s EXCEPT !.pc = "outerDelivery", !.claim = "restored"]

InnerRestore ==
    /\ s.pc = "innerRestore"
    /\ LET next == IF InPlace THEN "outerDescriptor" ELSE "outerDelivery" IN
       \/ s' = [s EXCEPT !.pc = next, !.claim = "restored", !.links = InnerLinks, !.payload = 0,
                        !.menuEdit = @ /\ ((Vendorized /\ SkipVendorizedRestore)
                                      \/ (layout = "plainWorking" /\ SkipWorkingRestore))]
       \* The outer descriptor cannot repair a failed inner generated-menu restore.
       \/ s' = [s EXCEPT !.pc = next, !.claim = "restored", !.recoveryError = TRUE]

RestoreDescriptor ==
    /\ s.pc \in {"childDescriptor", "outerDescriptor"}
    /\ LET next == IF s.pc = "childDescriptor" THEN "childLive" ELSE "component" IN
       \/ s' = [s EXCEPT !.pc = next, !.links = OriginalLinks, !.payload = 0]
       \/ s' = [s EXCEPT !.pc = next, !.recoveryError = TRUE]
       \/ s' = [s EXCEPT !.pc = next, !.recoveryError = TRUE, !.payload = 0]

RestoreComponent ==
    /\ s.pc = "component"
    /\ \/ s' = [s EXCEPT !.pc = "outerLive", !.mode = OriginalMode]
       \/ s' = [s EXCEPT !.pc = "packageRollback", !.recoveryError = TRUE]

ResolveLive == OriginalLive = "pkg" \/ OriginalLive \in s.saved
            \/ \E g \in Graphs: s.targets[g] = OriginalLive
RestoreLive ==
    /\ s.pc \in {"childLive", "outerLive"}
    /\ LET next == IF s.pc = "childLive" THEN "packageRollback" ELSE "verifyRollback" IN
       \/ /\ ResolveLive
          /\ s' = [s EXCEPT !.pc = next, !.live = OriginalLive]
       \/ /\ ~InPlace  \* no pending graph: existing live wiring wasn't changed
          /\ s' = [s EXCEPT !.pc = next, !.recoveryError = TRUE]

(* VerifyAttachedStateAfterDetachRollback compares mode/path and detached
   classification, not exact descriptor identities or graph bytes. *)
Classify(links, payload, delivery) ==
    IF delivery # Absent /\ delivery \in {links[1], links[2]} THEN "vendorized"
    ELSE IF payload > 0 \/ links[1] \in {"pkg", "w0", "w1"} THEN "detached"
    ELSE "notInstalled"

VerifyRollback ==
    /\ s.pc = "verifyRollback"
    /\ s' = [s EXCEPT !.pc = "packageRollback", !.recoveryError =
        @ \/ s.mode # OriginalMode \/
        Classify(s.links, s.payload, s.targets.delivery) # Classify(OriginalLinks, 0, OldDelivery)]

PackageRollback ==
    /\ s.pc = "packageRollback"
    /\ \/ s' = [s EXCEPT !.pc = "done", !.package = "baseline",
                        !.result = IF s.recoveryError THEN "recoveryError" ELSE s.claim]
       \/ s' = [s EXCEPT !.pc = "done", !.package = "unconfirmed",
                        !.recoveryError = TRUE, !.result = "recoveryError"]

Cleanup ==
    /\ s.pc \in {"cleanDelivery", "cleanWorking"}
    /\ LET g == IF s.pc = "cleanDelivery" THEN "delivery" ELSE "working" IN
       \E dropped \in {{}, {Before(g)}}:
          s' = [s EXCEPT !.pc = IF g = "delivery" THEN "cleanWorking" ELSE "pass",
                         !.saved = @ \ dropped]

Publish ==
    \/ /\ s.pc = "pass"
       /\ s' = [s EXCEPT !.pc = "destroy", !.result = "committed"]
    \/ /\ s.pc = "destroy"
       /\ s' = [s EXCEPT !.pc = "done", !.attached = FALSE]

Advance == UNCHANGED layout /\
    (Preflight \/ Build \/ SelectWorking \/ StageDelivery \/ SelectDelivery \/ VerifyAttached
     \/ PackageRestoreAndHandoff \/ ChildUnbind \/ RollbackDelivery \/ RollbackWorking
     \/ Populate \/ Inject \/ VerifyDelivery \/ InnerRestore \/ RestoreDescriptor
     \/ RestoreComponent \/ RestoreLive \/ VerifyRollback \/ PackageRollback \/ Cleanup \/ Publish)

Terminal == s.pc = "done"
Next == Advance \/ (Terminal /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars /\ WF_vars(Advance)
EventuallyTerminates == <>Terminal

TypeOK ==
    /\ layout \in Layouts
    /\ s.pc \in {"preflight", "build", "selectWorking", "stageDelivery", "selectDelivery",
                 "verifyAttached", "packageRestore", "childUnbind", "rollbackDelivery",
                 "rollbackWorking", "outerDelivery", "outerWorking", "populate", "inject",
                 "verifyDelivery", "innerRestore", "childDescriptor", "outerDescriptor",
                 "component", "childLive", "outerLive", "verifyRollback", "packageRollback",
                 "cleanDelivery", "cleanWorking", "pass", "destroy", "done"}
    /\ s.targets.working \in {Absent, "w0", "w1"}
    /\ s.targets.delivery \in {Absent, "d0", "d1"}
    /\ s.saved \subseteq OldIds
    /\ s.links \in {"none", "avatar", "pkg", "w0", "w1", "d0", "d1"} \X
                    {"avatar", "pkg", "w0", "w1", "d0", "d1"}
    /\ s.live \in {"pkg", "w0", "w1", "d0", "d1"}
    /\ s.mode \in {"package", "vendorized"}
    /\ s.payload \in 0..3
    /\ s.menuEdit \in BOOLEAN
    /\ s.package \in {"baseline", "unconfirmed"}
    /\ s.claim \in {"none", "rejected", "restored"}
    /\ s.attached \in BOOLEAN /\ s.verified \in BOOLEAN /\ s.recoveryError \in BOOLEAN
    /\ s.result \in {"running", "rejected", "restored", "recoveryError", "committed"}

BackupsPreservedUntilCommit ==
    ~s.verified => \A g \in Graphs:
        Before(g) # Absent => (s.targets[g] = Before(g) \/ Before(g) \in s.saved)

CommitRequiresVerifiedDelivery ==
    (s.result = "committed" \/ ~s.attached) =>
        s.verified /\ DeliveryReady /\ s.package = "baseline" /\ s.live = Selected
        /\ s.mode = (IF layout = "plainWorking" THEN "package" ELSE "vendorized")

ReportedRollbackRestoresCapturedBoundary ==
    s.result = "restored" =>
        /\ s.targets = [g \in Graphs |-> Before(g)]
        /\ s.links = OriginalLinks /\ s.payload = 0
        /\ s.live = OriginalLive /\ s.mode = OriginalMode /\ s.package = "baseline"

RecoveryFailsClosed ==
    (Terminal /\ s.recoveryError) => s.result = "recoveryError" /\ s.attached

FailureKeepsPrefab ==
    Terminal => s.result \in {"rejected", "restored", "recoveryError", "committed"}
                /\ IF s.result = "committed" THEN ~s.attached ELSE s.attached /\ ~s.verified

NoUnrestoredVendorizedMenu == (Vendorized /\ s.result = "restored") => ~s.menuEdit
NoUnrestoredWorkingMenu == (layout = "plainWorking" /\ s.result = "restored") => ~s.menuEdit
CommittedLinksResolve ==
    (s.result = "committed" /\ s.links[2] = "d0") => (s.targets.delivery = "d0" \/ "d0" \in s.saved)
=============================================================================
