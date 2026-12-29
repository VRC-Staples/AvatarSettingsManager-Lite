----------------------------- MODULE Lifecycle -----------------------------
EXTENDS TLC
CONSTANT Fault
CONSTANT SkipBudget
CONSTANT LoseDelivery

\* Source paths below are relative to Packages/com.staples.asm-lite/Editor/.
\* One selected avatar, at most one component, fresh UI descriptor inputs at
\* admission, serial commands, no selection changes, Undo, or external edits
\* to the component/assets. Budget can change before deferred execution; after
\* attachment/cleanup a new measurement may give a different budget class.
\* Descriptor root menu, parameter asset and custom FX are mutable avatar-owned
\* assets. Direct delivery inserts one removable presets subtree; no preexisting
\* generated references or default-FX stub assignment. Ownership, asset bytes,
\* VRCFury processing, rollback failures, and legacy wiring/routing are not proved.
\* Failures model pre-mutation rejection or restoration of attachment and runtime
\* evidence, except the explicitly non-atomic Add path below. Remove is
\* modeled on its normal path, not exceptions from Undo or saving assets.

Ops == {"Add", "Rebuild", "Vendorize", "Remove", "Detach", "ReturnAttached", "ReturnDetached"}
EntryPoints == {"UI", "QueuedAutomation"}
Primary == {"Add", "Rebuild", "ReturnDetached"}
UIConfirm == {"Remove", "Vendorize", "Detach"}

\* ASMLiteInstallationState.cs: ASMLiteInstallationStateService.Resolve.
\* Vendorized component flag wins with a component; without one, a vendorized
\* reference wins over runtime markers (ASMLiteGeneratedOwnershipPolicy.cs:
\* HasVendorizedReferences excludes WorkingAssets; HasRuntimeMarkers does not).
Avatar(mode, delivery, working) == [mode |-> mode, delivery |-> delivery, working |-> working]
Empty == Avatar("Absent", "None", FALSE)
Installations == [mode : {"Absent", "Package", "Vendorized"},
                  delivery : {"None", "Direct", "VendorMenu"}, working : BOOLEAN]
HasComponent(i) == i.mode # "Absent"
ToolState(i) ==
    CASE i.mode = "Vendorized" -> "Vendorized"
      [] i.mode = "Package" -> "PackageManaged"
      [] i.delivery = "VendorMenu" -> "Vendorized"
      [] i.delivery = "Direct" -> "Detached"
      [] OTHER -> "NotInstalled"

\* ASMLiteBuilder.ParameterBudget.cs: ASMLiteParameterBudget.BlocksGeneration.
\* Only the sign of excess matters. Unreadable always blocks, readable incomplete
\* can exceed the estimate, and exact capacity is allowed (not upload clearance).
Budgets == {"AtLimit", "EstimateOver", "CompleteOver", "Unreadable"}
Blocks(b) == b \in {"CompleteOver", "Unreadable"}

VARIABLES install, budget, advanced, run
vars == <<install, budget, advanced, run>>

\* AsmLiteWindowActionModel.cs: Build, CreateDescriptor, GetDefinition.
\* ASMLiteWindow.cs: DrawActionButton/DrawActionControl and DrawRemovePrefabAction
\* respect visibility; ExecuteQueuedVisibleAutomationAction and
\* ExecuteVisibleAutomationAction test availability and enabled, NOT visibility.
\* Begin models dispatch after dequeue; cancellation on disable and pre-dispatch
\* rejection are outside the model. PendingResolves applies only after admission.
\* Remove's confirmation is descriptor metadata. VendorizeAsmLite/DetachAsmLite
\* prompt inside the UI handlers; their queued wrappers skip those dialogs.
\* Detach always passes vendorizeToAssets:false on these two routes. The separate
\* Vendorize + Detach transaction and direct test-helper calls are outside scope.
Descriptors(i) ==
    IF HasComponent(i)
    THEN {"Rebuild", "Remove", "Detach", "Vendorize"}
         \cup (IF ToolState(i) = "Vendorized" THEN {"ReturnAttached"} ELSE {})
    ELSE IF ToolState(i) \in {"Detached", "Vendorized"}
         THEN {"ReturnDetached"} ELSE {"Add"}
Visible(i, expanded) == IF expanded THEN Descriptors(i) ELSE Descriptors(i) \cap Primary
Enabled(i, blocked) == IF blocked THEN Descriptors(i) \ Primary ELSE Descriptors(i)
Admitted(i, expanded, blocked, via) ==
    Enabled(i, blocked) \cap
      (IF via = "UI" THEN Visible(i, expanded) ELSE Ops \ {"Remove"})
NeedsConsent(op, via) == via = "UI" /\ op \in UIConfirm

PendingPhases == {"Prompt", "Ready", "AddBake", "DetachVerify", "RecoveryBuild"}
Outcomes == {"Done", "Failed", "Cancelled", "AddBakeFailed", "RecoveryFailed", "DetachRejected"}
Idle == [phase |-> "Idle", op |-> "None", via |-> "UI", consent |-> FALSE,
         blocked |-> FALSE, before |-> Empty]
Pending == run.phase \in PendingPhases
AtRest == ~Pending

Init == /\ install = Empty
        /\ budget = "AtLimit"
        /\ advanced = FALSE
        /\ run = Idle

SetBudget ==
    /\ AtRest \/ run.phase \in {"Ready", "AddBake", "RecoveryBuild"}
    /\ budget' \in Budgets \ {budget}
    /\ run' = IF AtRest THEN Idle ELSE run
    /\ UNCHANGED <<install, advanced>>

ToggleAdvanced ==
    /\ AtRest /\ HasComponent(install)
    /\ advanced' = ~advanced
    /\ run' = Idle
    /\ UNCHANGED <<install, budget>>

Begin(op, via) ==
    /\ AtRest
    /\ op \in Admitted(install, advanced, Blocks(budget), via)
    /\ run' = [phase |-> IF NeedsConsent(op, via) THEN "Prompt" ELSE "Ready",
               op |-> op, via |-> via, consent |-> FALSE,
               blocked |-> Blocks(budget), before |-> install]
    /\ UNCHANGED <<install, budget, advanced>>

Move(phase, image) ==
    /\ run' = [run EXCEPT !.phase = phase]
    /\ install' = image
    /\ UNCHANGED <<budget, advanced>>

Confirm ==
    /\ run.phase = "Prompt"
    /\ run' = [run EXCEPT !.phase = "Ready", !.consent = TRUE]
    /\ UNCHANGED <<install, budget, advanced>>

Cancel == run.phase = "Prompt" /\ Move("Cancelled", install)

\* ASMLiteWindow.cs: AddPrefabToAvatar/BakeAssets check budget; detached return
\* checks in ExecuteDetachedReturnToPackageManagedRecovery before cleanup and
\* again in the build. Vendorize is UI-enabled even over budget or already
\* vendorized, but VendorizeAttached requires PackageManaged and builds;
\* ASMLiteBuilder.cs: TryBuildWithDiagnostics checks budget. Plain Detach may
\* skip Build: TryDetachToDirectDelivery uses the owned WorkingAssets directory
\* (ASMLiteAssetPaths.ResolveGeneratedDirectory) or the vendorized directory.
RequiresBuildNow(op, i) ==
    op \in (Primary \cup {"Vendorize"})
    \/ (op = "Detach" /\ i.mode = "Package" /\ ~i.working)
BackendAdmits(op, i, b) ==
    /\ (SkipBudget \/ ~(RequiresBuildNow(op, i) /\ Blocks(b)))
    /\ (op # "Vendorize" \/ i.mode = "Package")

ReadyFailure ==
    /\ run.phase = "Ready"
    /\ LET op == run.op IN
       \/ ~BackendAdmits(op, install, budget)
       \/ op # "Remove"  \* Valid inputs for Remove; other operations can fail.
    /\ Move("Failed", install)

\* ASMLiteWindow.cs: AddPrefabToAvatar registers the attachment before the
\* initial BakeAssets(...stagePackageManagedGeneratedAssets:false). Failed bake
\* does not remove it. Explicit Rebuild passes true; ExecuteRebuild verifies
\* the staged graph and ApplyComponentVendorizedState sets the vendorized flag.
\* ASMLiteLifecycleTransactionService.cs: VendorizeAttached and
\* ExecuteAttachedReturnToPackageManaged likewise commit the respective flags.
Execute ==
    /\ run.phase = "Ready"
    /\ BackendAdmits(run.op, install, budget)
    /\ CASE run.op = "Add" -> Move("AddBake", Avatar("Package", "None", install.working))
          [] run.op \in {"Rebuild", "Vendorize"} -> Move("Done", Avatar("Vendorized", "None", TRUE))
          [] run.op = "ReturnAttached" -> Move("Done", Avatar("Package", "None", install.working))
          [] run.op = "Remove" -> Move("Done", Avatar("Absent", "None", install.working))
          [] run.op = "ReturnDetached" -> Move("RecoveryBuild", Avatar("Absent", "None", install.working))
          [] run.op = "Detach" ->
               Move("DetachVerify", Avatar(install.mode,
                    IF install.mode = "Vendorized" THEN "VendorMenu" ELSE "Direct", TRUE))

FinishAdd ==
    /\ run.phase = "AddBake"
    /\ \/ Move("AddBakeFailed", install)
       \/ /\ ~Blocks(budget)
          /\ Move("Done", Avatar("Package", "None", TRUE))

\* ExecuteDetachedReturnToPackageManagedRecovery preflights the prefab, captures
\* descriptor evidence before cleanup and retains the working backup until verify.
\* LoseDelivery simulates discarding the captured image after a failed recovery.
FinishRecovery ==
    /\ run.phase = "RecoveryBuild"
    /\ \/ Move("RecoveryFailed", IF LoseDelivery THEN install ELSE run.before)
       \/ /\ ~Blocks(budget)
          /\ Move("Done", Avatar("Package", "None", TRUE))

\* ASMLiteLifecycleTransactionService.cs: ResolveDetachSuccessState/ExecuteDirectDelivery;
\* ASMLiteLifecycleVerification.cs: VerifyDirectDeliveryState evaluates the
\* candidate as though the component were gone. ASMLiteWindow.cs: DetachAsmLite
\* must return on !result.Success before Undo.DestroyObjectImmediate.
\* Fault simulates deleting the prefab despite a rejected verification. The
\* service already restored descriptor evidence (ordinary detach may keep a
\* WorkingAssets graph created by Build before verification).
FinishDetach ==
    /\ run.phase = "DetachVerify"
    /\ \/ Move("Done", Avatar("Absent", install.delivery, install.working))
       \/ Move("DetachRejected", Avatar(IF Fault THEN "Absent" ELSE run.before.mode,
                                          run.before.delivery, install.working))

Advance == Confirm \/ Cancel \/ ReadyFailure \/ Execute \/ FinishAdd \/ FinishRecovery \/ FinishDetach
Next == SetBudget \/ ToggleAdvanced \/ (\E op \in Ops, via \in EntryPoints : Begin(op, via)) \/ Advance
Spec == Init /\ [][Next]_vars /\ WF_vars(Advance)

TypeOK ==
    /\ install \in Installations /\ budget \in Budgets /\ advanced \in BOOLEAN
    /\ run \in [phase : PendingPhases \cup Outcomes \cup {"Idle"},
               op : Ops \cup {"None"}, via : EntryPoints, consent : BOOLEAN,
               blocked : BOOLEAN, before : Installations]
    /\ (run.phase = "Idle") = (run.op = "None")

HierarchySeparatesAttachment ==
    /\ IF HasComponent(install) THEN Visible(install, FALSE) = {"Rebuild"}
       ELSE Visible(install, TRUE) = (IF install.delivery = "None" THEN {"Add"} ELSE {"ReturnDetached"})
    /\ ("ReturnAttached" \in Descriptors(install)) = (install.mode = "Vendorized")
    /\ (~HasComponent(install) /\ ToolState(install) = "Vendorized") =
       (install.mode = "Absent" /\ install.delivery = "VendorMenu")

AdmissionRespectsUI ==
    run.phase # "Idle" =>
      /\ run.op \in Descriptors(run.before)
      /\ (run.op \in Primary => ~run.blocked)
      /\ IF run.via = "UI" THEN run.op \in Visible(run.before, advanced)
         ELSE run.op # "Remove"
      /\ ((run.phase \notin {"Prompt", "Cancelled"} /\ run.via = "UI" /\ run.op \in UIConfirm)
          => run.consent)

\* Budget may change in Ready. Check the transition itself, not a later sample.
\* AddBake/RecoveryBuild can change budgets again, but successful completion
\* must recheck. A Detach reusing its graph need not invoke Build at all.
ExecutionBudget ==
    /\ (run.phase = "Done" /\ RequiresBuildNow(run.op, run.before) => ~Blocks(budget))
    /\ (run.phase = "DetachVerify" /\ RequiresBuildNow(run.op, run.before) => ~Blocks(budget))

FailureOutcomes ==
    /\ (run.phase \in {"Cancelled", "Failed"} => install = run.before)
    /\ (run.phase = "AddBakeFailed" => install = Avatar("Package", "None", run.before.working))
    /\ (run.phase = "RecoveryFailed" => ~HasComponent(install) /\ install.working = run.before.working)

DetachRequiresVerifiedDelivery ==
    /\ (run.phase = "DetachVerify" => HasComponent(install))
    /\ (run.phase = "DetachRejected" =>
          install.mode = run.before.mode /\ install.delivery = run.before.delivery)
    /\ (run.op = "Detach" /\ run.phase = "Done" =>
          ~HasComponent(install) /\ (IF run.before.mode = "Vendorized"
             THEN ToolState(install) = "Vendorized" ELSE ToolState(install) = "Detached"))

CommitsReachExpectedMode ==
    run.phase = "Done" /\ run.op # "Detach" =>
      CASE run.op \in {"Add", "ReturnAttached", "ReturnDetached"} -> ToolState(install) = "PackageManaged"
        [] run.op \in {"Rebuild", "Vendorize"} -> install.mode = "Vendorized" /\ install.working
        [] run.op = "Remove" -> ToolState(install) = "NotInstalled"

\* Local non-stuttering ability plus conditional liveness: once admitted, a
\* command settles if the prompt is answered and the synchronous work returns
\* (the single weak fairness assumption). No fairness on starting or success.
PendingCanAdvance == Pending => ENABLED <<Advance>>_vars
PendingResolves == Pending ~> AtRest

RecoveryPreservesPriorDelivery == run.phase = "RecoveryFailed" => install = run.before
=============================================================================
