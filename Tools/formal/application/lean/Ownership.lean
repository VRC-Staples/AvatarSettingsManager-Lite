import Std

namespace Ownership

-- ASMLiteGeneratedAssetMirrorService.cs: BuildVendorizeAvatarFolderKey selects among immediate
-- normalized, non-reparse directories. Keys are opaque; no hash/instance-ID uniqueness or restart guarantee.
def ownerMatches (key : String) (prior : Option String) (dir : String) : Bool :=
  dir.endsWith ("__" ++ key) || prior.any (fun k => dir.endsWith ("__" ++ k))

def ownerFolder (key : String) (prior : Option String) (dirs : List String) : Option String :=
  match dirs.filter (ownerMatches key prior) with
  | [] => some ("Avatar__" ++ key)
  | [dir] => some dir
  | _ => none -- IOException for ambiguous ownership

theorem retainsLegacyFolder (key prior dir : String) (rest : List String)
    (legacy : dir.endsWith ("__" ++ prior) = true)
    (unique : rest.filter (ownerMatches key (some prior)) = []) :
    ownerFolder key (some prior) (dir :: rest) = some dir := by
  simp [ownerFolder, ownerMatches, legacy, unique]

theorem refusesAmbiguousOwner (key : String) (prior : Option String) (a b : String)
    (rest : List String) (ha : ownerMatches key prior a = true)
    (hb : ownerMatches key prior b = true) : ownerFolder key prior (a :: b :: rest) = none := by
  simp [ownerFolder, ha, hb]

-- ASMLiteGeneratedOwnershipPolicy.cs: IsGeneratedRuntimeName; CtrlParam is ASMLite_Ctrl.
def runtimeName (name : String) : Bool := name.startsWith "ASMLite_" || name == "ASMLite_Ctrl"

-- IsOwnedVendorizedPayload: loads includes required assets/types; flat includes reparse checks;
-- files records the filename allowlist (after .meta stripping) and menu checks (internal submenu
-- or control button). ctrlExpr records the local Int control expression parameter.
structure Payload where
  loads : Bool
  flat : Bool
  files : List Bool
  ctrlExpr : Bool
  expressions : List String
  layers : List String
  fxParameters : List (String × Bool) -- name and is-Int

def validPayload (p : Payload) : Bool :=
  (p.loads && p.flat && p.files.all id && p.ctrlExpr && p.expressions.all runtimeName &&
    !p.layers.isEmpty && p.layers.all runtimeName) &&
    p.fxParameters.any (fun (name, isInt) => name == "ASMLite_Ctrl" && isInt)

-- ValidateVendorizedFolderForDelete; vendorized is the path classification, allowed is
-- active-path use or the same-parent __delete__ regex check. none = physically absent.
def mayDelete (expected : Option String) (active : String) (vendorized allowed : Bool)
    (p : Option Payload) : Bool :=
  -- mutation
  expected == some active && vendorized && allowed && p.all validPayload

-- A 1.1.0 package-linked graph is not deletable. Model the extra rebuild
-- admission separately: GUID/path resolution and exact menu topology are inputs.
def upgradeLegacy (expected : Option String) (folder : String)
    (attached references layout : Bool) : Bool :=
  expected == some folder && attached && references && layout

theorem legacyUpgradeRequiresEvidence (expected : Option String) (folder : String)
    (attached references layout : Bool)
    (accepted : upgradeLegacy expected folder attached references layout = true) :
    expected = some folder ∧ attached = true ∧ references = true ∧ layout = true := by
  simp_all [upgradeLegacy, Bool.and_eq_true, and_assoc]

-- Logical erasure after the inbound reference guard below. Fixed owner resolution
-- and filesystem snapshot; successful operations, no concurrent writes.
def removeFolder (expected : Option String) (active payload : String) (vendorized allowed : Bool)
    (store : String → Option Payload) (path : String) : Option Payload :=
  if path = payload ∧ mayDelete expected active vendorized allowed (store payload) = true then
    none
  else store path

theorem removeFolderPreservesOtherPaths (expected : Option String) (active payload path : String)
    (vendorized allowed : Bool) (store : String → Option Payload) (other : path ≠ payload) :
    removeFolder expected active payload vendorized allowed store path = store path := by
  simp [removeFolder, other]

theorem removeFolderRefusesOtherOwner (expected : Option String) (active payload : String)
    (vendorized allowed : Bool) (store : String → Option Payload) (other : expected ≠ some active) :
    removeFolder expected active payload vendorized allowed store = store := by
  funext path
  simp [removeFolder, mayDelete, other]

theorem removeFolderRefusesInvalidPayload (active payload : String) (store : String → Option Payload)
    (p : Payload) (present : store payload = some p) (invalid : validPayload p = false) :
    removeFolder (some active) active payload true true store = store := by
  funext path
  simp [removeFolder, mayDelete, present, Option.all, invalid]

theorem removeFolderIdempotent (expected : Option String) (active payload : String)
    (vendorized allowed : Bool) (store : String → Option Payload) :
    let erase := removeFolder expected active payload vendorized allowed
    erase (erase store) = erase store := by
  funext path
  by_cases hp : path = payload
  · subst path
    by_cases h : mayDelete expected active vendorized allowed (store payload) = true <;>
      simp [removeFolder, h]
  · simp [removeFolder, hp]

-- ASMLiteMigrationContinuityService.cs: CleanUpAvatarAssetsWithReport, layers of the first FX
-- entry if editable. IsGeneratedSourceAsset is fixed; no Unity dirty/save side effects.
def cleanFx (generatedSource : Bool) (layers : List String) : List String :=
  if generatedSource then layers else layers.filter (fun name => !runtimeName name)

theorem cleanFxPreservesUnmarked (source : Bool) (layers : List String) (name : String)
    (member : name ∈ layers) (unmarked : runtimeName name = false) :
    name ∈ cleanFx source layers := by
  cases source <;> simp [cleanFx, member, unmarked]

theorem cleanFxIdempotent (source : Bool) (layers : List String) :
    cleanFx source (cleanFx source layers) = cleanFx source layers := by
  cases source <;> simp [cleanFx, List.filter_filter]

-- IsOwnedVendorizedPayload accepts even UserFloat added to a valid FX controller;
-- the predicate checks for a control parameter, not that every FX parameter is generated.
theorem acceptsExtraFxParameter (p : Payload) (param : String × Bool)
    (valid : validPayload p = true) :
    validPayload {p with fxParameters := p.fxParameters ++ [param]} = true := by
  simp only [validPayload, Bool.and_eq_true] at valid ⊢
  exact ⟨valid.1, by simp [List.any_append, valid.2]⟩

-- BuildBackupNamePlan / TryParseBackupName: one successfully parsed existing name, after
-- exclusion expansion; first valid broker mapping and selected avatar names are inputs.
-- ASMLiteBuilder.cs: AddLegacyAliasDriverCopiesForSlot. Eligibility here includes
-- an unclaimed cell in an active slot with matching type (see Slots.admitAlias).
structure Legacy where
  text : String
  slot : Nat
  source : String

def planLegacy (b : Legacy) (excluded live : String → Bool) (mapped : String → Option String) :
    Option (String × Option String) :=
  if excluded b.source then none else some (b.text, (mapped b.source).filter live)

def aliasCopies (b : Legacy) (slot : Nat) (plan : Option (String × Option String)) :
    Option ((String × String) × (String × String)) := do
  let (old, assigned) ← plan
  let assigned ← assigned
  if b.slot = slot then some ((assigned, old), (old, assigned)) else none

theorem legacyCopiesPreserveIdentity (b : Legacy) (excluded live : String → Bool)
    (mapped : String → Option String) (assigned : String) (kept : excluded b.source = false)
    (found : mapped b.source = some assigned) (selected : live assigned = true) :
    aliasCopies b b.slot (planLegacy b excluded live mapped) =
      some ((assigned, b.text), (b.text, assigned)) := by
  simp [aliasCopies, planLegacy, kept, found, Option.filter, selected]

theorem legacyCopiesStayInSlot (b : Legacy) (slot : Nat) (plan : Option (String × Option String))
    (other : b.slot ≠ slot) : aliasCopies b slot plan = none := by
  rcases plan with _ | ⟨old, _ | assigned⟩ <;> simp [aliasCopies, other]

-- Each list index is a menu edge. The snapshot stores the original identities,
-- not a prefix that would conflate two links after retargeting.
def restoreLinks : List Bool → List Bool → List Bool
  | saved, [] => saved
  | [], _ => []
  | original :: saved, _ :: changed => original :: restoreLinks saved changed

theorem rollbackRestoresMixedLinks (before after : List Bool) :
    restoreLinks before after = before := by
  induction before generalizing after with
  | nil => cases after <;> rfl
  | cons head tail ih => cases after <;> simp [restoreLinks, ih]

-- VerifyGeneratedAssetBackupsUnreferenced and finalizer recheck. The inbound
-- list excludes internal edges; an unsaved owner may retain a saved dependency.
-- Completeness of AssetDatabase and live descriptor traversal is an assumption.
def finalize (folder : String) (inbound : List String) (savedOwner : Bool)
    (store : String → Option Payload) : String → Option Payload :=
  if inbound.contains folder || savedOwner then store
  else removeFolder (some folder) folder folder true true store

theorem outsideReferencePreserved (folder : String) (inbound : List String) (savedOwner : Bool)
    (store : String → Option Payload) (linked : folder ∈ inbound) :
    finalize folder inbound savedOwner store = store := by
  simp [finalize, linked]

theorem legacyBackupPreserved (folder : String) (inbound : List String)
    (store : String → Option Payload) (p : Payload) (present : store folder = some p)
    (packageLinks : p.files.all id = false) :
    finalize folder inbound false store = store := by
  have invalid : validPayload p = false := by simp [validPayload, packageLinks]
  unfold finalize
  split
  · rfl
  · exact removeFolderRefusesInvalidPayload folder folder store p present invalid

theorem savedOwnerPreserved (folder : String) (inbound : List String) (store : String → Option Payload) :
    finalize folder inbound true store = store := by
  simp [finalize]

theorem unreferencedBackupCollected (folder : String) (inbound : List String) (free : folder ∉ inbound)
    (store : String → Option Payload) (p : Payload) (valid : validPayload p = true)
    (present : store folder = some p) : finalize folder inbound false store folder = none := by
  simp [finalize, free, present, removeFolder, mayDelete, Option.all, valid]

end Ownership

#print axioms Ownership.retainsLegacyFolder
#print axioms Ownership.legacyUpgradeRequiresEvidence
#print axioms Ownership.legacyBackupPreserved
#print axioms Ownership.refusesAmbiguousOwner
#print axioms Ownership.removeFolderPreservesOtherPaths
#print axioms Ownership.removeFolderRefusesOtherOwner
#print axioms Ownership.removeFolderRefusesInvalidPayload
#print axioms Ownership.removeFolderIdempotent
#print axioms Ownership.cleanFxPreservesUnmarked
#print axioms Ownership.cleanFxIdempotent
#print axioms Ownership.acceptsExtraFxParameter
#print axioms Ownership.legacyCopiesPreserveIdentity
#print axioms Ownership.legacyCopiesStayInSlot
#print axioms Ownership.rollbackRestoresMixedLinks
#print axioms Ownership.outsideReferencePreserved
#print axioms Ownership.savedOwnerPreserved
#print axioms Ownership.unreferencedBackupCollected
