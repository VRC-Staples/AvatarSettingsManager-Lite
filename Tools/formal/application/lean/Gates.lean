import Std

/- ASMLiteParameterBudget and AsmLiteWindowActionModel.Build. Inputs are measured counts,
not a prediction of SDK rewrites. Arithmetic assumes no Int32 overflow. The Python
bridge also checks verify-unity-editmode-results.py on complete and sparse summaries. -/
namespace Gates

def blocked (limit original extra : Nat) (readable complete : Bool) : Bool :=
  !readable || (complete && decide (original + extra > limit))

theorem room (limit original extra : Nat) :
    blocked limit original extra true true = false ↔
    original ≤ limit ∧ extra ≤ limit - original := by
  simp [blocked]; omega

theorem estimates (limit original extra : Nat) (readable : Bool) :
    blocked limit original extra readable false = !readable := by simp [blocked]

theorem monotone (limit original extra more : Nat) (h : blocked limit original extra true true) :
    blocked limit original (extra + more) true true := by
  simp [blocked] at *; omega

-- The integer codes are the declared C# enum ordinals, not arbitrary sort order.
def primary (state : Nat) (attached : Bool) : Nat :=
  if attached then 1 else if state == 2 || state == 3 then 2 else 0

def advanced (state : Nat) (attached : Bool) : List Nat :=
  if attached then [3,4,5] ++ (if state == 3 then [6] else []) else []

theorem noDetachedRemoval (state : Nat) :
    3 ∉ primary state false :: advanced state false := by
  simp [primary, advanced]; split <;> decide

theorem attachedReturn (state : Nat) (attached : Bool) :
    6 ∈ advanced state attached ↔ attached = true ∧ state = 3 := by
  cases attached <;> by_cases h : state = 3 <;> simp [advanced, h]

-- Effective counts after case fallback. Strict forbids both skips and inconclusives.
def accept (total passed failed skipped inconclusive : Nat) (strict : Bool) : Bool :=
  decide (passed > 0 ∧ failed = 0 ∧ passed + failed + skipped + inconclusive = total ∧
    (strict = true → skipped + inconclusive = 0))

theorem accounted (n p f s i : Nat) (strict : Bool) (h : accept n p f s i strict) :
    p + f + s + i = n := by
  simp [accept] at h; omega

theorem strictAllPass (n p f s i : Nat) (h : accept n p f s i true) :
    n > 0 ∧ p = n ∧ f = 0 ∧ s = 0 ∧ i = 0 := by
  simp [accept] at h; omega

theorem permissiveNeedsPass (n p f s i : Nat) (strict : Bool) (h : accept n p f s i strict) :
    0 < p ∧ p ≤ n ∧ f = 0 := by
  simp [accept] at h; omega

def enabled (action : Nat) (denied : Bool) : Bool := action ≥ 3 || !denied
def visible (action : Nat) (expanded : Bool) : Bool := action < 3 || expanded

theorem primaryGate (state : Nat) (attached expanded : Bool) :
    visible (primary state attached) expanded ∧
    enabled (primary state attached) true = false := by
  have h : primary state attached < 3 := by
    unfold primary
    split
    · decide
    · split <;> decide
  simp [visible, enabled, h, Nat.not_le.mpr h]

theorem advancedGate (state action : Nat) (attached denied : Bool)
    (h : action ∈ advanced state attached) :
    visible action false = false ∧ enabled action denied := by
  have ha : 3 ≤ action := by
    cases attached <;> by_cases h3 : state = 3 <;> simp [advanced, h3] at h <;> omega
  simp [visible, enabled, ha, Nat.not_lt.mpr ha]

-- Descriptor wiring only. Handler dialogs and pre-dispatch cancellation are
-- separate from descriptor confirmation metadata and automation support.
def execution : Nat → String
  | 0 => "AddPrefab" | 1 => "Rebuild" | 2 | 6 => "ReturnToPackageManaged"
  | 3 => "RemovePrefab" | 4 => "Detach" | 5 => "Vendorize" | _ => "None"

end Gates
#print axioms Gates.room
#print axioms Gates.estimates
#print axioms Gates.monotone
#print axioms Gates.noDetachedRemoval
#print axioms Gates.attachedReturn
#print axioms Gates.accounted
#print axioms Gates.strictAllPass
#print axioms Gates.permissiveNeedsPass
#print axioms Gates.primaryGate
#print axioms Gates.advancedGate

open Gates

def main : IO Unit := do
  for n in [0, 8191, 8192, 8193, 16384] do
    for extra in [0, 1, 8] do
      for readable in [false, true] do
        for complete in [false, true] do
          IO.println s!"B {n} {extra} {readable} {complete} {blocked 8192 n extra readable complete}"
  for state in [:4] do
    for attached in [false, true] do
      for expanded in [false, true] do
        for denied in [false, true] do
          for a in primary state attached :: advanced state attached do
            IO.println s!"A {state} {attached} {expanded} {denied} {a} {visible a expanded} {enabled a denied} {a == 3} {execution a} {a != 3}"
  for n in [:4] do
    for p in [:4] do
      for f in [:2] do
        for s in [:2] do
          for i in [:2] do
            for strict in [false, true] do
              for sparse in [false, true] do
                IO.println s!"C {n} {p} {f} {s} {i} {strict} {sparse} {accept n p f s i strict}"
