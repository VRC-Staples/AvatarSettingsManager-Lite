import Std

namespace Slots

-- Packages/com.staples.asm-lite/Editor/ASMLiteBuilder.cs: GetFinalAvatarParams,
-- AddDiscoveredVrcFuryParams and AddSlotLayer. `included` is the resolved selection,
-- after name filtering/exclusion expansion. `Fin n` indexes the C# slots 1..n.
-- Model completed, local driver actions on distinct, type-compatible physical cells.
-- No Animator timing, SDK conversions/clamping, persistence, or VRCFury binding proof.
inductive Kind where | bool | int | float
abbrev RawDefault := Int × { d : Nat // 0 < d }
abbrev Value : Kind → Type
  | .bool => Bool | .int => Int | .float => RawDefault

-- Finite source defaults represented as exact fractions; Int assumes in-range cast.
-- CreateExpressionSchema stores the raw default; AddSlotLayer emits the typed Set.
def typedDefault : (k : Kind) → RawDefault → Value k
  | .bool, r => r.1 != 0
  | .int, r => r.1.tdiv (Int.ofNat r.2.val)
  | .float, r => r

structure Cell (α : Type) where
  canonical : α
  aliases : List α

-- ASMLiteMigrationContinuityService.cs: BuildBackupNamePlan admits only active,
-- type-compatible aliases on cells not claimed by any active canonical cell.
-- AddLegacyAliasDriverCopiesForSlot appends alias loads after the canonical copy.
-- Alias values are in reverse driver order: the last write wins. Unmatched storage
-- is inert. The ordered-write model below checks the guard before cell abstraction.
def Cell.read (c : Cell α) : α := c.aliases.head?.getD c.canonical
def Cell.write (c : Cell α) (v : α) : Cell α := ⟨v, c.aliases.map fun _ => v⟩

inductive Action where | save | load | reset
structure State {Key : Type u} (kind : Key → Kind) (n : Nat) where
  live : (p : Key) → Value (kind p)
  backup : Fin n → (p : Key) → Cell (Value (kind p))
  ctrl : Nat

variable {Key : Type u} {kind : Key → Kind} {n : Nat}

-- ASMLiteSharedResetBuildCallback.cs: TryShareLiveResetDrivers can split live Sets
-- from backup Sets/ack; this models the completed effect, not their timing/order.
def run (included : Key → Bool) (defaults : Key → RawDefault)
    (a : Action) (s : Fin n) (x : State kind n) : State kind n where
  live p := if included p then match a with
    | .save => x.live p
    | .load => (x.backup s p).read
    -- mutation
    | .reset => typedDefault (kind p) (defaults p)
    else x.live p
  backup t p := if t = s ∧ included p = true then match a with
    | .save => (x.backup t p).write (x.live p)
    | .load => x.backup t p
    | .reset => (x.backup t p).write (typedDefault (kind p) (defaults p))
    else x.backup t p
  ctrl := 0

theorem read_write (c : Cell α) (v : α) : (c.write v).read = v := by
  cases c with | mk _ aliases => cases aliases <;> rfl

theorem save_load (x : State kind n) (selected : Key → Bool) (d : Key → RawDefault)
    (s : Fin n) (p : Key) (h : selected p = true) (edited : (q : Key) → Value (kind q)) :
    (run selected d .load s { run selected d .save s x with live := edited }).live p = x.live p := by
  simp [run, h, read_write]

theorem save_load_frames (x : State kind n) (selected : Key → Bool) (d : Key → RawDefault) (s : Fin n) :
    (run selected d .save s x).live = x.live ∧ (run selected d .load s x).backup = x.backup := by
  constructor
  · funext p; simp [run]
  · funext t p; simp [run]

theorem reset_defaults (x : State kind n) (selected : Key → Bool) (d : Key → RawDefault)
    (s : Fin n) (p : Key) (h : selected p = true) :
    let y := run selected d .reset s x
    y.live p = typedDefault (kind p) (d p) ∧ y.backup s p = (x.backup s p).write (y.live p) ∧
    (run selected d .load s y).live p = y.live p := by
  simp [run, h, read_write]

theorem preserves_excluded (x : State kind n) (selected : Key → Bool) (d : Key → RawDefault)
    (a : Action) (s t : Fin n) (p : Key) (h : selected p = false) :
    let y := run selected d a s x
    y.live p = x.live p ∧ y.backup t p = x.backup t p := by simp [run, h]

theorem preserves_other_slots (x : State kind n) (selected : Key → Bool) (d : Key → RawDefault)
    (a : Action) (s t : Fin n) (p : Key) (h : t ≠ s) :
    (run selected d a s x).backup t p = x.backup t p := by simp [run, h]

-- Counterexample to canonical-only Load: e.g. differing saved Ints 7 (canonical)
-- and 2 (one mapped alias) load 2, because the alias copy follows the canonical one.
theorem divergent_alias_overrides (canonical legacy : α) (h : canonical ≠ legacy) :
    (Cell.mk canonical [legacy]).read = legacy ∧ (Cell.mk canonical [legacy]).read ≠ canonical := by
  exact ⟨rfl, Ne.symm h⟩

-- Attached generation for selected O and A with mapping O→A. Each source
-- emits its canonical write followed by an admitted alias write (only A has
-- a candidate here). Save is last-write-wins; Reset deduplicates by destination,
-- retaining the first Set. Load copies canonical first, then the alias.
-- Destination identifies a physical name, not a source or parsed slot spelling.
-- Slot activity and a single existing declaration per physical cell are assumed.
inductive Destination where | old | assigned | legacy deriving DecidableEq

def admitAlias (cell : Destination) (compatible : Bool) : Option Destination :=
  if cell != .old && cell != .assigned && compatible then some cell else none

def orderedWrites (oldFirst : Bool) (alias : Option Destination) (o a : Int) : List (Destination × Int) :=
  let old := [(.old, o)]
  let assigned := (.assigned, a) :: (alias.map fun key => (key, a)).toList
  if oldFirst then old ++ assigned else assigned ++ old

def applyWrites (first : Bool) (writes : List (Destination × Int)) (key : Destination) : Option Int :=
  let order := if first then writes else writes.reverse
  (order.find? (fun w => decide (w.1 = key))).map Prod.snd

def loadMapped (alias : Option Destination) (bank : Destination → Option Int) : Option Int × Option Int :=
  (bank .old, (alias.bind bank).orElse (fun _ => bank .assigned))

def guardedRoundTrip (reset oldFirst : Bool) (cell : Destination) (compatible : Bool) (o a : Int) :
    Option Int × Option Int :=
  let alias := admitAlias cell compatible
  loadMapped alias (applyWrites reset (orderedWrites oldFirst alias o a))

theorem guarded_overlapping_save_load (oldFirst : Bool) (o a : Int) :
    guardedRoundTrip false oldFirst .old true o a = (some o, some a) := by
  cases oldFirst <;> try rfl

theorem guarded_overlapping_reset_load (oldFirst : Bool) (o a : Int) :
    guardedRoundTrip true oldFirst .old true o a = (some o, some a) := by
  cases oldFirst <;> try rfl

theorem compatible_legacy_continuity (reset oldFirst : Bool) (o a saved : Int) :
    let alias := admitAlias .legacy true
    let bank := applyWrites reset (orderedWrites oldFirst alias o a)
    bank .legacy = some a ∧ loadMapped alias bank = (some o, some a) ∧
    loadMapped alias (fun | .old => some o | .assigned => some a | .legacy => some saved) =
      (some o, some saved) := by
  cases reset <;> cases oldFirst <;> exact ⟨rfl, rfl, rfl⟩

theorem incompatible_legacy_is_inert (reset oldFirst : Bool) (o a saved : Int) :
    let alias := admitAlias .legacy false
    let bank := applyWrites reset (orderedWrites oldFirst alias o a)
    bank .legacy = none ∧ guardedRoundTrip reset oldFirst .legacy false o a = (some o, some a) ∧
    loadMapped alias (fun | .old => some o | .assigned => some a | .legacy => some saved) =
      (some o, some a) := by
  cases reset <;> cases oldFirst <;> try exact ⟨rfl, rfl, rfl⟩

-- Negative controls disable the ownership guard for O's physical cell.
def sharedWrites (o a : Int) : List (Destination × Int) := orderedWrites true (some .old) o a
def loadOverlapping (bank : Destination → Option Int) : Option Int × Option Int :=
  loadMapped (some .old) bank

theorem overlappingSave (o a : Int) (h : o ≠ a) :
    let loaded := loadOverlapping (applyWrites false (sharedWrites o a))
    loaded = (some a, some a) ∧ loaded.1 ≠ some o := by
  exact ⟨rfl, fun he => h (Option.some.inj he).symm⟩

theorem overlappingReset (o a : Int) (h : o ≠ a) :
    let loaded := loadOverlapping (applyWrites true (sharedWrites o a))
    loaded = (some o, some o) ∧ loaded.2 ≠ some a := by
  exact ⟨rfl, fun he => h (Option.some.inj he)⟩

-- ASMLiteBuilder.cs: Validate, PopulateExpressionMenu, AddSlotLayer; the generated
-- root has one wrapper, not the avatar's merged root. Labels/icons are omitted.
def offset : Action → Nat | .save => 1 | .load => 2 | .reset => 3
def code (s : Fin n) (a : Action) : Nat := s.val * 3 + offset a
inductive Control where | button (parameter : String) (value : Nat) | submenu (controls : List Control)
def button (s : Fin n) (a : Action) : Control := .button "ASMLite_Ctrl" (code s a)
def slotMenu (s : Fin n) : List Control :=
  [.submenu [button s .save], button s .load, .submenu [button s .reset]]
def presetsMenu (n : Nat) : List Control := (List.finRange n).map fun s => .submenu (slotMenu s)
def rootMenu (n : Nat) : List Control := [.submenu (presetsMenu n)]

theorem preset_slot_shape (s : Fin n) : .submenu
    [.submenu [.button "ASMLite_Ctrl" (s.val * 3 + 1)], .button "ASMLite_Ctrl" (s.val * 3 + 2),
     .submenu [.button "ASMLite_Ctrl" (s.val * 3 + 3)]] ∈ presetsMenu n :=
  List.mem_map.mpr ⟨s, by simp, rfl⟩

-- Validate accepts 1..8; HasControlButton in ASMLiteParameterBudgetBuildGuard.cs
-- recognizes 1..24. Idle (0) is never a generated button value.
theorem code_range (s : Fin n) (a : Action) (h : n ≤ 8) :
    1 ≤ code s a ∧ code s a ≤ 3 * n ∧ 3 * n ≤ 24 := by
  have hs := s.isLt
  cases a <;> simp only [code, offset] <;> omega

theorem code_unique (s t : Fin n) (a b : Action) (h : code s a = code t b) : s = t ∧ a = b := by
  have he : s.val = t.val := by cases a <;> cases b <;> simp only [code, offset] at h <;> omega
  refine ⟨Fin.ext he, ?_⟩
  cases a <;> cases b <;> simp_all [code, offset] <;> omega

inductive Fits : List Control → Prop where
  | node {cs} : cs.length ≤ 8 → (∀ child, .submenu child ∈ cs → Fits child) → Fits cs

theorem generated_menus_fit (n : Nat) (h : n ≤ 8) : Fits (rootMenu n) := by
  apply Fits.node
  · change 1 ≤ 8
    decide
  · intro presets hp
    simp only [rootMenu, List.mem_singleton, Control.submenu.injEq] at hp
    subst presets
    apply Fits.node
    · simpa [presetsMenu] using h
    · intro actions ha
      simp only [presetsMenu, List.mem_map] at ha
      obtain ⟨s, _, hs⟩ := ha
      have he := Control.submenu.inj hs
      subst actions
      apply Fits.node
      · change 3 ≤ 8
        decide
      · intro confirm hc
        simp [slotMenu, button] at hc
        rcases hc with rfl | rfl <;> exact Fits.node (by change 1 ≤ 8; decide) (by simp)

end Slots

#print axioms Slots.read_write
#print axioms Slots.save_load
#print axioms Slots.save_load_frames
#print axioms Slots.reset_defaults
#print axioms Slots.preserves_excluded
#print axioms Slots.preserves_other_slots
#print axioms Slots.divergent_alias_overrides
#print axioms Slots.guarded_overlapping_save_load
#print axioms Slots.guarded_overlapping_reset_load
#print axioms Slots.compatible_legacy_continuity
#print axioms Slots.incompatible_legacy_is_inert
#print axioms Slots.overlappingSave
#print axioms Slots.overlappingReset
#print axioms Slots.preset_slot_shape
#print axioms Slots.code_range
#print axioms Slots.code_unique
#print axioms Slots.generated_menus_fit
