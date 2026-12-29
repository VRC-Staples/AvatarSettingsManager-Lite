----------------------------- MODULE Presets ------------------------------
EXTENDS Naturals, TLC
\* ASMLiteBuilder.PopulateExpressionMenu and AddSlotLayer. Two slots, selected
\* Bool with nonzero default, one excluded Bool. Save/Clear use confirmation
\* submenus, Load is direct. Live edits can occur before confirmation. A press
\* latches the input; completed driver effects are atomic. No claim about SDK
\* execution, split shared-reset acknowledgement timing, or alias collisions.
CONSTANT Fault
VARIABLES live, excluded, bank, saved, choice, request, phase, priorExcluded, answer
vars == <<live,excluded,bank,saved,choice,request,phase,priorExcluded,answer>>
Init == /\ live \in 0..1 /\ excluded \in 0..1
        /\ bank = [i \in 1..2 |-> 1] /\ saved = <<1,1>>
        /\ choice = 0 /\ request = "idle" /\ phase = "idle"
        /\ priorExcluded = excluded /\ answer = "idle"
Choose == /\ phase = "idle"
          /\ choice' \in 1..2 /\ request' \in {"save","load","reset"}
          /\ phase' = IF request' = "load" THEN "pressed" ELSE "confirm"
          /\ priorExcluded' = excluded /\ answer' = "idle"
          /\ UNCHANGED <<bank,saved,live,excluded>>
Edit == /\ phase # "pressed" /\ live' \in 0..1 /\ excluded' \in 0..1
        /\ answer' = "idle" /\ UNCHANGED <<bank,saved,choice,request,priorExcluded,phase>>
Cancel == /\ phase = "confirm" /\ phase' = "idle" /\ request' = "idle"
          /\ UNCHANGED <<bank,saved,choice,priorExcluded,live,excluded,answer>>
Press == /\ phase = "confirm" /\ phase' = "pressed" /\ priorExcluded' = excluded
         /\ UNCHANGED <<bank,saved,choice,request,live,excluded,answer>>
Apply == /\ phase = "pressed" /\ phase' = "idle" /\ request' = "idle" /\ answer' = request
         /\ live' = CASE request = "load" -> bank[choice]
                        [] request = "reset" -> 1 [] OTHER -> live
         /\ bank' = CASE request = "save" -> [bank EXCEPT ![IF Fault THEN 1 ELSE choice] = live]
                        [] request = "reset" -> [bank EXCEPT ![choice] = 1]
                        [] OTHER -> bank
         /\ saved' = IF request = "load" THEN saved ELSE
                       [i \in 1..2 |-> IF i # choice THEN saved[i] ELSE IF request = "reset" THEN 1 ELSE live]
         /\ UNCHANGED <<choice,priorExcluded,excluded>>
Next == Choose \/ Edit \/ Cancel \/ Press \/ Apply
Spec == Init /\ [][Next]_vars /\ WF_vars(Apply)
Isolated == bank = saved
Unselected == answer # "idle" => excluded = priorExcluded
Loaded == answer = "load" => live = saved[choice]
Cleared == answer = "reset" => (live = 1 /\ bank[choice] = 1)
Resolved == \A op \in {"save","load","reset"}: (phase = "pressed" /\ request = op) ~> (answer = op)
=============================================================================
