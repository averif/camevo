# Phase 7 • Windows Store release preparation

Local implementation and test packages, 23 December 2026. No public
release. See the [submission draft](STORE_SUBMISSION.md) and
[packaging instructions](RUNBOOK.md).

## Product decisions

- Use Microsoft Store distribution, checkout, licensing and updates. Proposed
  US price $9.99 once. Checkout shows the actual localized Store price.
  No direct sales, payment keys, custom updater or new runtime dependencies.
- The Store edition includes images, data, PDF, slides, editing and file
  actions. Media remains a private x64 preview pending redistribution review.
  The Store build ignores the developer media override. Existing unpackaged
  editions remain unrestricted and show their preview status.
- Open **Plan and updates** in the tray to see the remaining allowance,
  unlock Pro, restore purchases, open Store updates or read local legal pages.
  Updates are managed by Microsoft Store. WheelConvt has no polling loop.
  Optional Store startup uses a disabled-by-default package startup task.
- Store builds request the app license at launch, when opening the plan
  window and after checkout or restore. An active app license and active
  matching durable add-on are required. A checkout result by itself cannot
  grant Pro. A successful refresh can remove it. A failed refresh preserves
  the last verified entitlement in this session. At cold start free limits
  apply until the Store returns a valid entitlement. No billing credentials
  or local Pro flag are saved.

## Counting rules and limits

A free Windows user has 30 jobs on this device per UTC calendar month.
Parallel workers reserve slots under a lock. One successful input counts
once, including split and extraction operations with several outputs. A
combined PDF or ZIP counts once. Partial results that saved a file count.
A failed, cancelled or skipped job without output costs nothing. Undo
does not refund. File actions never enter the conversion pipelines.

The plan and month are fixed when a batch starts. An overlapping start
is ignored. Jobs beyond the remaining slots are skipped with a tray notice.
If an earlier reservation fails, retry skipped jobs after the batch ends.
The month and count are saved by atomic replacement in package local data
at batch completion. A competing process, invalid counter or inaccessible
storage blocks new free reservations. A write failure surfaces a warning
and leaves the preceding counter intact. A clock rollback does not reset
a recorded month. This is a local convenience limit. App resets, cleared
data or a crash before settlement may reduce the recorded count.

## Local verification

The full check passed with 1,630 tests, no skips, clean formatting and a
passing dependency-license check. Two native timeouts during simultaneous
packaging did not recur on the isolated run with the same test limits.

- Tests exercise simultaneous reservations, competing instances, cancellation,
  UTC rollover, corrupt data, multi-output jobs and Pro. A Windows UI test
  uses a fake catalog and checkout to verify the free count, pending purchase
  and restore flow. No real purchase was attempted.
- The React production build includes the three linked draft policies.
- Windows SDK BuildTools 10.0.26100.9457 produced x64 and ARM64 MSIX files
  using the local test identity. The x64 loose-layout self-test exercised
  JPEG, PDF, Resize, subtitles, PDF text and a PowerPoint round trip.
  The ARM64 build was inspected only.
- Both packages include the expected signer and signature entry. Disposable
  certificates are intentionally untrusted. SignTool reported an untrusted
  root on x64. The independent SHA-256 block-map check covered 548 x64 and
  547 ARM64 entries. No certificate was installed or retained as a PFX.

## Outstanding release work

The owner must supply a real Store identity, finalize pricing, support and
legal pages, review third-party rights and authorize submission. Complete
the device matrix and a private Store flight before charging anyone. No
Partner Center, production signing, install, upgrade, live entitlement,
refund or uninstall has been verified. The Store worker uses a dedicated
per-session AppContainer and leaves package ACLs alone. It attempts profile
removal on orderly exit. A forced exit can leave that profile behind.
Installed worker access and cleanup are specific acceptance checks.
