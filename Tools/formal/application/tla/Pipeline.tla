----------------------------- MODULE Pipeline -----------------------------
EXTENDS Naturals, TLC
\* Tools/ci/bin/run-editmode-local.sh -> verify-unity-editmode-results.py.
\* Two invocations with a private directory each. A run can write neither,
\* either or both files. "partial" has passes but unaccounted outcomes.
\* A known teardown marker is usable only without a product error.
CONSTANTS Fault, SkipLogIsolation, AllowPartial
VARIABLES run, phase, xmlRun, summary, logRun, cleanMarker, exit, accepted
vars == <<run,phase,xmlRun,summary,logRun,cleanMarker,exit,accepted>>
Init == /\ run = 0 /\ phase = "ready" /\ xmlRun = 0 /\ summary = "missing"
        /\ logRun = 0 /\ cleanMarker = FALSE /\ exit = "none" /\ accepted = FALSE
Start == /\ phase = "ready" /\ run < 2
         /\ run' = run + 1 /\ phase' = "started"
         /\ xmlRun' = IF Fault THEN xmlRun ELSE 0
         /\ summary' = IF Fault THEN summary ELSE "missing"
         /\ logRun' = IF SkipLogIsolation THEN logRun ELSE 0
         /\ cleanMarker' = IF SkipLogIsolation THEN cleanMarker ELSE FALSE
         /\ accepted' = FALSE /\ exit' = "none"
Finish == /\ phase = "started" /\ phase' = "verify"
          /\ exit' \in {"0","133","failure"}
          /\ \/ UNCHANGED <<xmlRun,summary>>
             \/ /\ xmlRun' = run /\ summary' \in {"pass","partial","failed"}
          /\ \/ UNCHANGED <<logRun,cleanMarker>>
             \/ /\ logRun' = run /\ cleanMarker' \in BOOLEAN
          /\ UNCHANGED <<run,accepted>>
AllowedExit == exit = "0" \/ (exit = "133" /\ cleanMarker)
Verify == /\ phase = "verify" /\ phase' = "ready"
          /\ accepted' = (AllowedExit /\ (summary = "pass" \/ (AllowPartial /\ summary = "partial")))
          /\ UNCHANGED <<run,xmlRun,summary,logRun,cleanMarker,exit>>
Next == Start \/ Finish \/ Verify \/ (phase = "ready" /\ run = 2 /\ UNCHANGED vars)
Spec == Init /\ [][Next]_vars /\ WF_vars(Next)
Fresh == accepted => xmlRun = run
FreshLog == accepted /\ exit = "133" => logRun = run
Passing == accepted => summary \in {"pass", "partial"} /\ AllowedExit
Complete == accepted => summary = "pass"
Finished == <> (run = 2 /\ phase = "ready")
=============================================================================
