------------------------------- MODULE Smoke -------------------------------
EXTENDS Naturals, FiniteSets

(***************************************************************************
Source paths below are relative to Packages/com.staples.asm-lite/Tests/Editor/
Support/SmokeProtocol/ in the current checkout.

ASMLiteSmokeOverlayHost.cs, ASMLiteSmokeOverlayHostRunner:
* Tick / ProcessCommandFiles: snapshot validated files, sort by commandSeq,
  skip processed commandIds, then advance the current run if there was also
  an active run at tick entry. HandleCommand takes Max, not a contiguous
  sequence or replay gate.
* HandleRunSuite / TickActiveRun / HandleAbortRun / CompleteActiveRun: one
  active run; suite-started is its first durable command marker. An early
  abort records the abort ID, not the run command ID. Passed goes idle;
  failure and abort go to review-required, which rejects a direct RunSuite.
* HandleShutdownSession checks fixture and scene safety before accepting.
  Rejection preserves the current phase without a durable marker. Acceptance
  unregisters, clears active work and ends this poll even if native exit returns.
* Start / RecoverLastEventSequence: keep disk, recover processed IDs, drop
  the in-memory run/review, reset lastCommandSeq, seed the ordinal above
  occupied run entries, and start ready again. ASMLiteSmokeProtocol.cs,
  RecoverProcessedCommandIds / ShouldEventMarkCommandProcessed:
  command-rejected is not a durable marker.
* EmitRunArtifacts / BuildNUnitXml, ASMLiteSmokeArtifactWriter.cs,
  PublishRunArtifacts, and ASMLiteSmokeArtifactPaths.cs, CreateRunDirectory /
  WriteNewAtomically: one fresh directory per ordinal and suite, not per
  protocol runId. Result follows slice, NUnit and (for failure) failure.json.
  Aborted renders Failed in NUnit.

Fault TRUE injects the former reset-and-overwrite behavior; the other flags
independently inject result-first publication, acknowledgement of a refused
shutdown, or keeping the poll and active run alive after accepting shutdown.

Bounds: one writer/host, one suite, four validated files with distinct IDs
and sequence numbers (first run, matching abort, shutdown, second run), one
restart at a poll boundary or the failed-artifact publication cut, and three
run slots. FirstRun is present at boot; other files can arrive before any
subsequent poll. Files persist. Boot/restart admission and I/O succeed
except for the modeled interruption. Phase timing, raw event sequences,
JSON/XML contents, malformed files, review decisions, individual byte writes
and crash durability are out of scope. The slice is represented by its
publication owner, not asserted to contain only events from that run.
***************************************************************************)

CONSTANTS Fault, FaultExposeFailedResult, FaultAcknowledgeRefusal, FaultDispatchAfterShutdown
VARIABLES host, inbox, poll, durable, disk, published
vars == <<host, inbox, poll, durable, disk, published>>

FirstRun == 1
Abort == 2
Shutdown == 3
SecondRun == 4
Commands == 1..4
RunCommands == {FirstRun, SecondRun}
Slots == 1..3
Attempts == RunCommands \cup {c + 4 : c \in RunCommands}
Statuses == {"passed", "failed", "aborted"}

NoPoll == [open |-> FALSE, pending |-> {}, previous |-> 0, hadRun |-> FALSE]
Boot(epoch, seen, ordinal) ==
    [state |-> "ready", live |-> TRUE, epoch |-> epoch, seen |-> seen, refused |-> FALSE,
     lastCommand |-> 0, run |-> 0, phase |-> "none", ordinal |-> ordinal]
NoResult == [owner |-> 0, status |-> "none"]
NoNUnit == [owner |-> 0, status |-> "none"]
EmptySlot == [result |-> NoResult, slice |-> 0, nunit |-> NoNUnit, failure |-> 0]

Init ==
    /\ host = Boot(0, {}, 0)
    /\ inbox = {FirstRun}
    /\ poll = NoPoll
    /\ durable = {}
    /\ disk = [slot \in Slots |-> EmptySlot]
    /\ published = {}

MaxOf(S) == CHOOSE n \in S : \A m \in S : m <= n
MinOf(S) == CHOOSE n \in S : \A m \in S : m >= n
HasRun == host.run # 0
Unseen == inbox \ host.seen
\* Ghost attempt identity: the real protocol runId repeats on command replay.
Attempt == host.run + 4 * host.epoch
Occupied == {slot \in Slots : disk[slot] # EmptySlot}
VisibleSlots == {slot \in Slots : disk[slot].result # NoResult}

PublishFile ==
    /\ ~poll.open
    /\ \E id \in Commands \ inbox : inbox' = inbox \cup {id}
    /\ UNCHANGED <<host, poll, durable, disk, published>>

Restart ==
    /\ ~poll.open \/ host.phase = "publishing"
    /\ host.epoch = 0
    /\ host' = Boot(1, durable, IF Fault THEN 0 ELSE MaxOf(Occupied \cup {0}))
    /\ poll' = NoPoll
    /\ UNCHANGED <<inbox, durable, disk, published>>

BeginTick ==
    /\ ~poll.open /\ host.live /\ (Unseen # {} \/ HasRun)
    /\ poll' = [open |-> TRUE, pending |-> Unseen, previous |-> 0, hadRun |-> HasRun]
    /\ UNCHANGED <<host, inbox, durable, disk, published>>

MarkDispatched(id) ==
    [host EXCEPT !.seen = @ \cup {id}, !.lastCommand = MaxOf({@, id})]

StartRun(h, id) ==
    /\ host' = [h EXCEPT !.run = id, !.phase = "armed", !.state = "running"]
    /\ UNCHANGED <<durable, disk, published>>

NUnitStatus(status) == IF status = "passed" THEN "Passed" ELSE "Failed"

CompleteRun(h, status, commandMarkers) ==
    LET slot == h.ordinal + 1
        bundle == [result |-> [owner |-> Attempt, status |-> status],
                   slice |-> Attempt, nunit |-> [owner |-> Attempt, status |-> NUnitStatus(status)],
                   failure |-> IF status = "failed" THEN Attempt ELSE disk[slot].failure]
    IN /\ host' = [h EXCEPT !.run = 0, !.phase = "none", !.ordinal = slot,
                              !.state = IF status = "passed" THEN "idle" ELSE "review-required"]
       /\ durable' = durable \cup commandMarkers
       /\ disk' = [disk EXCEPT ![slot] = bundle]
       /\ published' = published \cup {[slot |-> slot, bundle |-> bundle]}

HandleShutdown(h, taken) ==
    /\ \/ /\ host' = [h EXCEPT !.refused = TRUE]
          /\ durable' = IF FaultAcknowledgeRefusal THEN durable \cup {Shutdown} ELSE durable
          /\ poll' = taken
       \/ /\ durable' = durable \cup {Shutdown}
          /\ IF FaultDispatchAfterShutdown /\ (taken.pending # {} \/ (taken.hadRun /\ HasRun))
             THEN /\ host' = [h EXCEPT !.live = FALSE, !.state = "exiting"]
                  /\ poll' = taken
             ELSE /\ host' = [h EXCEPT !.live = FALSE, !.state = "exiting", !.run = 0, !.phase = "none"]
                  /\ poll' = NoPoll
    /\ UNCHANGED <<disk, published>>

Dispatch ==
    /\ poll.open /\ poll.pending # {}
    /\ host.live \/ FaultDispatchAfterShutdown
    /\ LET id == MinOf(poll.pending)
           h == MarkDispatched(id)
           taken == [poll EXCEPT !.pending = @ \ {id}, !.previous = id]
       IN IF id = Shutdown
          THEN HandleShutdown(h, taken)
          ELSE /\ poll' = taken
               /\ CASE id = Abort /\ h.run = FirstRun /\ h.state = "running" ->
                         CompleteRun(h, "aborted", {id})
                    [] id \in RunCommands /\ h.run = 0 /\ h.state \notin {"running", "review-required"} ->
                         StartRun(h, id)
                    [] OTHER ->
                         /\ host' = h
                         /\ UNCHANGED <<durable, disk, published>>
    /\ UNCHANGED inbox

ReadyToAdvance == poll.open /\ poll.pending = {} /\ poll.hadRun /\ HasRun

EmitSuiteStarted ==
    /\ ReadyToAdvance /\ host.phase = "armed"
    /\ host' = [host EXCEPT !.phase = "working"]
    /\ durable' = durable \cup {host.run}
    /\ poll' = NoPoll
    /\ UNCHANGED <<inbox, disk, published>>

ResolveSuiteOutcome ==
    /\ ReadyToAdvance /\ host.phase = "working"
    /\ \E status \in {"passed", "failed"} : host' = [host EXCEPT !.phase = status]
    /\ poll' = NoPoll
    /\ UNCHANGED <<inbox, durable, disk, published>>

CommitPassed ==
    /\ ReadyToAdvance /\ host.phase = "passed"
    /\ CompleteRun(host, "passed", {host.run})
    /\ poll' = NoPoll
    /\ UNCHANGED inbox

PrepareFailedEvidence ==
    /\ ReadyToAdvance /\ host.phase = "failed"
    /\ host' = [host EXCEPT !.phase = "publishing"]
    /\ disk' = [disk EXCEPT ![host.ordinal + 1] =
           [@ EXCEPT !.result = IF FaultExposeFailedResult THEN [owner |-> Attempt, status |-> "failed"] ELSE @,
                     !.slice = Attempt, !.nunit = [owner |-> Attempt, status |-> "Failed"],
                     !.failure = IF FaultExposeFailedResult THEN @ ELSE Attempt]]
    /\ UNCHANGED <<poll,inbox,durable,published>>
CommitFailed ==
    /\ ReadyToAdvance /\ host.phase = "publishing"
    /\ CompleteRun(host, "failed", {host.run})
    /\ poll' = NoPoll
    /\ UNCHANGED inbox

FinishTick ==
    /\ poll.open /\ poll.pending = {} /\ (~poll.hadRun \/ ~HasRun)
    /\ poll' = NoPoll
    /\ UNCHANGED <<host, inbox, durable, disk, published>>

\* Real quiescence: no callback after unregister, or a live heartbeat/rescan
\* with neither an unseen command nor a run. Time and heartbeat are projected out.
Quiescent ==
    /\ ~poll.open /\ (~host.live \/ (Unseen = {} /\ ~HasRun))
    /\ UNCHANGED vars

Next ==
    \/ PublishFile \/ Restart \/ BeginTick
    \/ Dispatch
    \/ EmitSuiteStarted \/ ResolveSuiteOutcome \/ CommitPassed \/ PrepareFailedEvidence \/ CommitFailed
    \/ FinishTick \/ Quiescent

Spec == Init /\ [][Next]_vars

TypeOK ==
    /\ host \in [state : {"ready", "idle", "running", "review-required", "exiting"},
                 live : BOOLEAN, epoch : 0..1, seen : SUBSET Commands, refused : BOOLEAN,
                 lastCommand : 0..4, run : RunCommands \cup {0},
                 phase : {"none", "armed", "working", "passed", "failed", "publishing"}, ordinal : Slots \cup {0}]
    /\ (host.phase = "none") <=> ~HasRun
    /\ inbox \in SUBSET Commands
    /\ poll \in [open : BOOLEAN, pending : SUBSET Commands, previous : 0..4, hadRun : BOOLEAN]
    /\ durable \subseteq Commands
    /\ LET Owners == Attempts \cup {0}
           Results == [owner : Owners, status : Statuses \cup {"none"}]
           NUnit == [owner : Owners, status : {"none", "Passed", "Failed"}]
           Bundles == [result : Results, slice : Owners, nunit : NUnit, failure : Owners]
       IN /\ disk \in [Slots -> Bundles]
          /\ published \subseteq [slot : Slots, bundle : Bundles]

PollOrder ==
    /\ poll.pending \subseteq (inbox \ host.seen)
    /\ poll.previous <= host.lastCommand
    /\ \A id \in poll.pending : poll.previous < id

DurableCommandsNotPending == durable \subseteq host.seen

VisibleReferencesResolve ==
    \A slot \in VisibleSlots :
        LET bundle == disk[slot]
            result == bundle.result
        IN /\ result.owner \in Attempts /\ result.status \in Statuses
           /\ bundle.slice = result.owner
           /\ bundle.nunit = [owner |-> result.owner, status |-> NUnitStatus(result.status)]
           /\ result.status = "failed" => bundle.failure = result.owner

ReviewHasResult ==
    host.state = "review-required" =>
        /\ ~HasRun
        /\ host.ordinal \in VisibleSlots
        /\ disk[host.ordinal].result.status \in {"failed", "aborted"}

\* Keep the original publication claims even when evidence is partially replaced.
CompletedRunArtifactsRetained ==
    \A claim \in published : disk[claim.slot] = claim.bundle

ShutdownIsTerminal == ~host.live => host.state = "exiting" /\ poll = NoPoll /\ ~HasRun
RefusalNotAcknowledged == host.refused => Shutdown \notin durable

=============================================================================
