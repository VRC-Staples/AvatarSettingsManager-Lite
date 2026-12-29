------------------------------ MODULE Listing ------------------------------
EXTENDS Naturals
\* Website/app.js rowMoreMenu. Row zero lacks a URL. The handler reads the
\* stored URL, not the clicked row. Model one change event at a time while open;
\* assume timer delivery, not browser targeting or Fluent event generation.
CONSTANT Fault, WrongRow, MissingHandler
VARIABLES visible, selected, url, listener, handlers, activated, opened, transfers
vars == <<visible,selected,url,listener,handlers,activated,opened,transfers>>
Init == /\ visible = FALSE /\ selected = 0 /\ url = 0 /\ listener = "none"
        /\ handlers = IF Fault \/ MissingHandler THEN 0 ELSE 1
        /\ activated = FALSE /\ opened = 0 /\ transfers = 0
Show(p) == /\ ~visible /\ visible' = TRUE /\ selected' = p /\ listener' = "pending"
           /\ url' = IF WrongRow /\ url # 0 THEN url ELSE p
           /\ handlers' = IF Fault /\ handlers < 2 THEN handlers + 1 ELSE handlers
           /\ activated' = FALSE /\ opened' = 0 /\ transfers' = 0
Arm == /\ listener = "pending" /\ listener' = "armed"
       /\ UNCHANGED <<visible,selected,url,handlers,activated,opened,transfers>>
Outside == /\ listener = "armed" /\ listener' = "none" /\ visible' = FALSE
           /\ UNCHANGED <<selected,url,handlers,activated,opened,transfers>>
Download == /\ visible /\ activated' = TRUE
            /\ opened' = IF handlers = 0 THEN 0 ELSE url
            /\ transfers' = IF url = 0 THEN 0 ELSE handlers
            /\ UNCHANGED <<visible,selected,url,listener,handlers>>
Next == (\E p \in 0..2: Show(p)) \/ Arm \/ Outside \/ Download
Spec == Init /\ [][Next]_vars /\ WF_vars(Arm)
OneTransfer == activated => opened = selected /\ transfers = (IF selected = 0 THEN 0 ELSE 1)
HiddenUnarmed == ~visible => listener = "none"
EventuallyArmed == listener = "pending" ~> listener = "armed"
=============================================================================
