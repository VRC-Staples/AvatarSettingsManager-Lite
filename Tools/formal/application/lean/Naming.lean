import Std

namespace Naming

-- Packages/com.staples.asm-lite/Editor/ASMLiteToggleNameBroker.cs:
-- PlanDeterministicGlobalNames, ComparePlannedCandidateAssignments and
-- BuildPreReservedDescriptorNames, per descriptor. Inputs are already discovered,
-- sanitized and keyed (BuildDeterministicBaseName/BuildStableCollisionTieBreakKey),
-- and reservations are only the successfully read nonblank names. No reflection,
-- restore, collision counters or other VRCFury globals. Strings model well-formed
-- UTF-16; Nat suffixes assume decimal formatting and no C# int overflow.
structure Candidate where
  baseName : String
  tieKey : String
  componentId : Int

def utf16 (s : String) : List Nat := s.toList.flatMap fun c =>
  let n := c.toNat
  if n < 65536 then [n] else [55296 + (n - 65536) / 1024, 56320 + (n - 65536) % 1024]

abbrev Indexed := Candidate × Nat

-- Equal raw keys can occur on identically named siblings; ownership can change
-- if their instance ID order changes. Original index is the final fallback.
def before (a b : Indexed) : Bool :=
  ((compare (utf16 a.1.baseName) (utf16 b.1.baseName)).then
    ((compare (utf16 a.1.tieKey) (utf16 b.1.tieKey)).then
      ((compare a.1.componentId b.1.componentId).then (compare a.2 b.2)))) != .gt

def suffix (base : String) (n : Nat) : String := (base ++ "_") ++ Nat.repr n

-- mutation
def preferredSuffix (rank : Nat) : Nat := if rank = 0 then 2 else rank + 2

theorem suffixInjective (base : String) {i j : Nat} (h : suffix base i = suffix base j) : i = j :=
  Nat.repr_injective ((String.append_right_inj (base ++ "_")).mp h)

-- Erase only in the search's termination measure; later probes cannot equal
-- any erased probe. The actual namespace is never cleared or narrowed.
def firstFree (base : String) (used : List String) (i : Nat) :
    {j : Nat // i ≤ j ∧ suffix base j ∉ used ∧
      ∀ k, i ≤ k → k < j → suffix base k ∈ used} :=
  if h : suffix base i ∈ used then
    let r := firstFree base (used.erase (suffix base i)) (i + 1)
    ⟨r.val, by
      have hj := r.property.1
      refine ⟨by omega, ?_, ?_⟩
      · intro hm
        exact r.property.2.1 ((List.mem_erase_of_ne (fun he => by
          have := suffixInjective base he
          omega)).mpr hm)
      · intro k hki hkj
        by_cases he : k = i
        · simpa [he] using h
        · exact List.mem_of_mem_erase (r.property.2.2 k (by omega) hkj)⟩
  else
    ⟨i, Nat.le_refl _, h, fun _ hk hl => by omega⟩
termination_by used.length
decreasing_by
  rw [List.length_erase_of_mem h]
  have := List.length_pos_of_mem h
  omega

def pick (used : List String) (base : String) (rank : Nat) : {n : String // n ∉ used} :=
  if h : rank = 0 ∧ base ∉ used then ⟨base, h.2⟩ else
    let r := firstFree base used (preferredSuffix rank)
    ⟨suffix base r.val, r.property.2.1⟩

theorem publishedPreferred (base : String) (used : List String) (rank : Nat)
    (h : (if rank = 0 then base else suffix base (rank + 2)) ∉ used) :
    (pick used base rank).val = if rank = 0 then base else suffix base (rank + 2) := by
  by_cases hz : rank = 0
  · have hb : base ∉ used := by simpa [hz] using h
    simp [pick, hz, hb]
  · have hf : suffix base (rank + 2) ∉ used := by simpa [hz] using h
    have hp : preferredSuffix rank = rank + 2 := by simp [preferredSuffix, hz]
    simp only [pick, hz, false_and, dite_false, ite_false]
    rw [hp, firstFree]
    simp [hf]

theorem leastSuffix (base : String) (used : List String) (rank : Nat)
    (h : rank ≠ 0 ∨ base ∈ used) :
    ∃ j, (if rank = 0 then 2 else rank + 2) ≤ j ∧
      (pick used base rank).val = suffix base j ∧
      ∀ k, (if rank = 0 then 2 else rank + 2) ≤ k → k < j → suffix base k ∈ used := by
  have hp : (if rank = 0 then 2 else rank + 2) = preferredSuffix rank := by simp only [preferredSuffix]
  rw [hp]
  have hg : ¬ (rank = 0 ∧ base ∉ used) := fun ⟨h0, hb⟩ => h.elim (· h0) hb
  let r := firstFree base used (preferredSuffix rank)
  refine ⟨r.val, r.property.1, ?_, r.property.2.2⟩
  simp [pick, hg, r]

abbrev Result := List (Indexed × String) × List String

def allocate (used : List String) (prev : Option String) (next : Nat) : List Indexed → Result
  | [] => ([], used)
  | c :: cs =>
    let rank := if prev = some c.1.baseName then next else 0
    let name := (pick used c.1.baseName rank).val
    let rest := allocate (name :: used) (some c.1.baseName) (rank + 1) cs
    ((c, name) :: rest.1, rest.2)

def plan (used : List String) (cs : List Candidate) : Result :=
  allocate used none 0 (cs.zipIdx.mergeSort before)

theorem allocateInvariant (used : List String) (prev : Option String) (next : Nat)
    (cs : List Indexed) :
    let r := allocate used prev next cs
    r.1.map Prod.fst = cs ∧ (r.1.map Prod.snd).Nodup ∧
      (∀ n ∈ r.1.map Prod.snd, n ∉ used) ∧ r.2 = (r.1.map Prod.snd).reverse ++ used := by
  induction cs generalizing used prev next with
  | nil => simp [allocate]
  | cons c cs ih =>
    let rank := if prev = some c.1.baseName then next else 0
    let name := (pick used c.1.baseName rank).val
    let rest := allocate (name :: used) (some c.1.baseName) (rank + 1) cs
    obtain ⟨hc, hn, hf, hs⟩ := ih (name :: used) (some c.1.baseName) (rank + 1)
    change c :: rest.1.map Prod.fst = c :: cs ∧ (name :: rest.1.map Prod.snd).Nodup ∧
      (∀ n ∈ name :: rest.1.map Prod.snd, n ∉ used) ∧
      rest.2 = (name :: rest.1.map Prod.snd).reverse ++ used
    refine ⟨congrArg (c :: ·) hc, List.nodup_cons.mpr ⟨?_, hn⟩, ?_, ?_⟩
    · exact fun hm => hf name hm (by simp)
    · intro n hm
      rcases List.mem_cons.mp hm with rfl | hm
      · exact (pick used c.1.baseName rank).property
      · exact fun hu => hf n hm (List.mem_cons_of_mem _ hu)
    · simpa [List.reverse_cons, List.append_assoc] using hs

theorem planInvariant (used : List String) (cs : List Candidate) :
    let r := plan used cs
    (r.1.map (Prod.fst ∘ Prod.fst)).Perm cs ∧ (r.1.map Prod.snd).Nodup ∧
      (∀ n ∈ r.1.map Prod.snd, n ∉ used) ∧ r.2 = (r.1.map Prod.snd).reverse ++ used := by
  obtain ⟨hc, hn, hf, hs⟩ := allocateInvariant used none 0 (cs.zipIdx.mergeSort before)
  refine ⟨?_, hn, hf, hs⟩
  change ((allocate used none 0 (cs.zipIdx.mergeSort before)).1.map _).Perm cs
  rw [← List.map_map, hc]
  simpa only [List.zipIdx_map_fst] using (List.mergeSort_perm cs.zipIdx before).map Prod.fst

-- A generated suffix can be a different group's bare base; independent group
-- namespaces would issue the same name twice. The later group retries at _2.
theorem interGroupCollision : ((plan ["ASM_VF_M__Avatar_Node", "ASM_VF_M__Avatar_Node_2"]
    [⟨"ASM_VF_M__Avatar_Node_3", "c", 3⟩, ⟨"ASM_VF_M__Avatar_Node", "b", 2⟩,
      ⟨"ASM_VF_M__Avatar_Node", "a", 1⟩]).1.map fun a => (a.1.2, a.2)) =
    [(2, "ASM_VF_M__Avatar_Node_3"), (1, "ASM_VF_M__Avatar_Node_4"),
      (0, "ASM_VF_M__Avatar_Node_3_2")] := by cbv

-- Empty reservations distinguish rank-based assignment from rank-zero retry.
theorem orderedPair : ((plan [] [⟨"Base", "z", 1⟩, ⟨"Base", "a", 2⟩]).1.map
    fun a => (a.1.2, a.2)) = [(1, "Base"), (0, "Base_3")] := by cbv

-- An authored global absent from the descriptor reservation set can collide.
theorem unscannedGlobal : ((plan [] [⟨"ASM_VF_M__Avatar_Node", "M", 1⟩]).1.map Prod.snd) =
    ["ASM_VF_M__Avatar_Node"] := by cbv

end Naming

#print axioms Naming.suffixInjective
#print axioms Naming.publishedPreferred
#print axioms Naming.leastSuffix
#print axioms Naming.allocateInvariant
#print axioms Naming.planInvariant
#print axioms Naming.interGroupCollision
#print axioms Naming.orderedPair
#print axioms Naming.unscannedGlobal
