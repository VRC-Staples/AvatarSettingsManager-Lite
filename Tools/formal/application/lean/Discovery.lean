import Std

namespace Discovery

-- Editor/ASMLiteBuilder.cs: GetFinalAvatarParams filters but does not dedup the descriptor.
-- MergeAssignedVrcFuryToggleParams/AddDiscoveredVrcFuryParams seed an ordinal set from it,
-- then take assigned toggles, planned toggles, stable controllers, planned controllers in order.
-- Rows carry opaque payload IDs. Inputs are broker results, not Unity/VRCFury traversal or bake.
-- Eligibility abstracts null/empty (descriptor) vs null/whitespace (broker) and generated names
-- (ASMLiteGeneratedOwnershipPolicy.IsGeneratedRuntimeName). For the merge proof, exclusions
-- are already expanded by ExpandExcludedNamesWithToggleMappings; counts are not modeled.
abbrev Row := String × Nat

def exactFilter (eligible : Row → Bool) (excluded : List String) (rows : List Row) : List Row :=
  rows.filter fun p => eligible p && decide (p.1 ∉ excluded)

theorem mem_exactFilter (eligible : Row → Bool) (excluded : List String) (rows : List Row) (row : Row) :
    row ∈ exactFilter eligible excluded rows ↔ row ∈ rows ∧ eligible row ∧ row.1 ∉ excluded := by
  simp [exactFilter]

def fresh (seen : List String) : List Row → List Row
  | [] => []
  | p :: ps =>
    if p.1 ∈ seen then fresh seen ps
    -- mutation: omit p.1 from the seen set after accepting p.
    else p :: fresh (p.1 :: seen) ps

theorem fresh_mem (seen : List String) (rows : List Row) (key : String) :
    key ∈ (fresh seen rows).map Prod.fst ↔ key ∉ seen ∧ key ∈ rows.map Prod.fst := by
  induction rows generalizing seen with
  | nil => simp [fresh]
  | cons p ps ih =>
    by_cases hp : p.1 ∈ seen <;> by_cases hk : key = p.1
    · subst key; simp [fresh, hp, ih]
    · simp only [fresh, ite_eq_left hp, ih, List.map_cons, List.mem_cons, hk, false_or]
    · subst key; simp [fresh, hp]
    · simp only [fresh, ite_eq_right hp, List.map_cons, List.mem_cons, hk, false_or, ih]

theorem fresh_nodup (seen : List String) (rows : List Row) :
    ((fresh seen rows).map Prod.fst).Nodup := by
  induction rows generalizing seen with
  | nil => simp [fresh]
  | cons p ps ih =>
    by_cases hp : p.1 ∈ seen
    · simpa [fresh, hp] using ih seen
    · simp [fresh, hp, fresh_mem, ih]

def first (rows : List Row) (key : String) : Option Row := rows.find? fun p => decide (p.1 = key)

theorem fresh_first (seen : List String) (rows : List Row) (key : String) :
    first (fresh seen rows) key = if key ∈ seen then none else first rows key := by
  induction rows generalizing seen with
  | nil => by_cases h : key ∈ seen <;> simp [fresh, first, h]
  | cons p ps ih =>
    by_cases hp : p.1 ∈ seen <;> by_cases hk : p.1 = key
    · subst key; simp [fresh, hp, ih]
    · simpa [fresh, hp, first, List.find?_cons, hk] using ih seen
    · subst key; simp [fresh, hp, first]
    · specialize ih (p.1 :: seen)
      simp [first, Ne.symm hk] at ih
      simp [fresh, hp, first, hk, ih]

-- Both inputs have passed exactFilter with their respective eligibility predicate.
def merge (seed broker : List Row) : List Row := seed ++ fresh (seed.map Prod.fst) broker

theorem merge_first (seed broker : List Row) (key : String) :
    first (merge seed broker) key = first (seed ++ broker) key := by
  have step : first (merge seed broker) key =
      (first seed key).or (if key ∈ seed.map Prod.fst then none else first broker key) := by
    rw [merge, ← fresh_first]; simp [first]
  rw [step]
  have append : first (seed ++ broker) key = (first seed key).or (first broker key) := by
    simp [first]
  rw [append]
  cases h : first seed key with
  | some p => rfl
  | none =>
    have absent : key ∉ seed.map Prod.fst := by
      intro hm
      obtain ⟨p, hp, hkey⟩ := List.mem_map.mp hm
      have hn := List.find?_eq_none.mp (show seed.find? _ = none from h) p hp
      simp [hkey] at hn
    simp [absent]

theorem merge_complete (seed broker : List Row) (key : String) :
    key ∈ (merge seed broker).map Prod.fst ↔ key ∈ (seed ++ broker).map Prod.fst := by
  simp only [merge, List.map_append, List.mem_append, fresh_mem]
  by_cases h : key ∈ seed.map Prod.fst <;> simp [h]

theorem merge_nodup (seed broker : List Row) (h : (seed.map Prod.fst).Nodup) :
    ((merge seed broker).map Prod.fst).Nodup := by
  rw [merge, List.map_append, List.nodup_append]
  refine ⟨h, fresh_nodup _ _, ?_⟩
  rintro a ha _ hb rfl
  exact ((fresh_mem _ _ _).mp hb).1 ha

-- The descriptor branch has no seen check; both payloads survive.
theorem descriptor_duplicates_survive :
    ¬ ((merge (exactFilter (fun _ => true) [] [("Mode", 0), ("Mode", 1)]) []).map Prod.fst).Nodup := by
  decide

-- Editor/ASMLiteParameterBackupPresetResolver.cs: TryResolveExactExcludedNames uses an
-- ordinal visible set (nonblank, distinct). BuildFriendlyNameLookup skips empty normalized
-- keys and marks multi-key collisions ambiguous. NormalizeFriendlyName is an opaque function
-- here: no claims about .NET trim/slash handling, diagnostics or whole-request atomicity.
def only : List String → Option String
  | [name] => some name
  | _ => none

theorem only_some (xs : List String) (name : String) (unique : xs.Nodup) :
    only xs = some name ↔ name ∈ xs ∧ ∀ other ∈ xs, other = name := by
  cases xs with
  | nil => simp [only]
  | cons a tail =>
    cases tail with
    | nil => simp [only, eq_comm]
    | cons b rest =>
      simp only [only, reduceCtorEq, false_iff]
      intro ⟨_, all⟩
      have ha := all a (by simp)
      have hb := all b (by simp)
      exact (List.nodup_cons.mp unique).1 (by simp [ha, hb])

def resolveOne (norm : String → String) (visible : List String) (requested : String) : Option String :=
  if requested ∈ visible then some requested
  else if norm requested = "" then none
  else only (visible.filter fun name => decide (norm name = norm requested))

theorem resolve_exact (norm : String → String) (visible : List String) (requested : String)
    (h : requested ∈ visible) : resolveOne norm visible requested = some requested := by
  simp [resolveOne, h]

theorem resolve_friendly (norm : String → String) (visible : List String) (requested name : String)
    (unique : visible.Nodup) (notExact : requested ∉ visible) :
    resolveOne norm visible requested = some name ↔
      norm requested ≠ "" ∧ (name ∈ visible ∧ norm name = norm requested) ∧
        ∀ other ∈ visible, norm other = norm requested → other = name := by
  by_cases h : norm requested = ""
  · simp [resolveOne, notExact, h]
  · have filtered := unique.sublist (List.filter_sublist (p := fun n => decide (norm n = norm requested)))
    simp [resolveOne, notExact, h, only_some _ _ filtered, and_imp]

-- The window passes resolved keys through draft, snapshots and builder. For
-- membership, ordinal deduplication is immaterial; all these stages drop blanks
-- without changing the keys. Alias expansion is separate and not modeled here.
def persistExclusions (blank : String → Bool) (names : List String) : List String :=
  names.filter fun name => !blank name

theorem mem_persistExclusions (blank : String → Bool) (names : List String) (name : String) :
    name ∈ persistExclusions blank names ↔ name ∈ names ∧ blank name = false := by
  simp [persistExclusions]

def filterForRequest (norm : String → String) (blank : String → Bool) (visible : List String)
    (requested : String) (eligible : Row → Bool) (rows : List Row) : List Row :=
  exactFilter eligible (persistExclusions blank (resolveOne norm visible requested).toList) rows

theorem resolved_exclusion_filters_only_exact_key (norm : String → String) (blank : String → Bool)
    (visible : List String) (requested name : String) (eligible : Row → Bool) (rows : List Row) (row : Row)
    (resolved : resolveOne norm visible requested = some name) (nonblank : blank name = false) :
    row ∈ filterForRequest norm blank visible requested eligible rows ↔
      row ∈ rows ∧ eligible row ∧ row.1 ≠ name := by
  rw [filterForRequest, mem_exactFilter, resolved]
  simp [persistExclusions, nonblank]

-- Executable ASCII approximation of friendly-name lookup, also used by main.
def normalizeAsciiFriendly (s : String) : String :=
  String.intercalate "/"
    (((s.replace "\\" "/").splitOn "/").map (fun t => t.trimAscii.toString) |>.filter (· != ""))

theorem exact_exclusions_keep_distinct_spellings :
    let blank := fun (s : String) => s == ""
    let rows : List Row := [(" Mode ", 0), ("Mode", 1), ("Eyes//Tint", 2), ("Eyes/Tint", 3), ("Eyes\\Tint", 4)]
    let visible := rows.map Prod.fst
    let remaining := filterForRequest normalizeAsciiFriendly blank visible " Mode " (fun _ => true) rows
    filterForRequest normalizeAsciiFriendly blank visible "Eyes//Tint" (fun _ => true) remaining =
      [("Mode", 1), ("Eyes/Tint", 3), ("Eyes\\Tint", 4)] := by
  decide

end Discovery

#print axioms Discovery.mem_exactFilter
#print axioms Discovery.fresh_mem
#print axioms Discovery.fresh_nodup
#print axioms Discovery.fresh_first
#print axioms Discovery.merge_first
#print axioms Discovery.merge_complete
#print axioms Discovery.merge_nodup
#print axioms Discovery.descriptor_duplicates_survive
#print axioms Discovery.only_some
#print axioms Discovery.resolve_exact
#print axioms Discovery.resolve_friendly
#print axioms Discovery.mem_persistExclusions
#print axioms Discovery.resolved_exclusion_filters_only_exact_key
#print axioms Discovery.exact_exclusions_keep_distinct_spellings

-- Executable ASCII corpus for the production resolver. Empty normalized names
-- cannot be friendly matches; a literal slash-only key can still win exactly.
def main : IO Unit := do
  for visible in [[], ["A/B"], ["A//B"], ["A/B", "A//B"], ["A//B", "A/B", "A\\B"], ["/", " A/B "]] do
    for key in ["A/B", "A//B", "A\\B", " A/B ", "a/b", "/", "//", " A / B "] do
      let result := Discovery.resolveOne Discovery.normalizeAsciiFriendly visible key
      IO.println s!"E {String.intercalate "," visible}|{key}|{result.getD "-"}"
