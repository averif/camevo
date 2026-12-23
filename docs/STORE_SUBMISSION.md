# WheelConvt Store submission draft

No reservation, account changes, sale or upload has been made. Keep this
private until the owner approves release and completes the following steps.

## Product setup

1. Reserve WheelConvt or confirm the final name. Record the Partner Center
   package identity name, publisher distinguished name and publisher display
   name. Verify the owner, banking, tax setup and distribution rights.
2. Choose a free Windows desktop app under Utilities & tools. Configure one
   durable, non-expiring add-on with product ID `wheelconvt_pro`, display
   name WheelConvt Pro and the description “Remove the monthly conversion
   limit with a one-time purchase.” Proposed US price $9.99. Check each
   market and tax treatment before enabling it. The app reads the local
   formatted price and Store ID from the linked catalog.
3. Finalize the publisher's identity, contact, terms, privacy, retention,
   third-party notices and refunds with the owner and appropriate reviewers.
   Replace the draft wording in landing/public/legal and publish the reviewed
   site over HTTPS. Supply live privacy and support URLs in the listing.
4. Complete age ratings, availability and accessibility declarations based
   on actual testing. Capture screenshots on Windows with synthetic files.
   Show a conversion wheel, editing tools, the actions shelf and Plan and
   updates. Exclude personal paths, unrelated windows and preview-only media.
5. Use a new, increasing version with fourth component zero. In PowerShell
   with the three approved identity variables and SDK directory set, run

~~~powershell
./scripts/store.ps1 -SdkBin $sdk -IdentityName $name -Publisher $publisher -PublisherDisplayName $displayName -Version 1.0.0.0
~~~

The Partner parameter set generates unsigned MSIX packages for Store signing
and refuses the local identity and marked policy drafts. Do not submit test
packages. Validate both architectures with the Windows App Certification Kit
and a private Store flight before public submission. Check that the Store
associated app and add-on resolve for designated test accounts. Obtain
explicit approval before transactions or publication.

## Listing copy

**Short description**

Convert files in File Explorer with a quick drag and a tap. Work locally,
batch files and save separate copies.

**Description**

Drag a file, tap Shift and drop it on a format. Tap Ctrl for editing tools
or Alt for Windows file actions. Prefer a keyboard? Select files in Explorer
and press Ctrl+Alt+Space. Resize photos, combine them into a PDF, split PDF
pages or convert subtitles and data files. Undo sends the most recent
conversion outputs to the Recycle Bin. Move relocates files after confirmation.

Includes 30 successful conversion or editing jobs per UTC calendar month
on this PC for each Windows user. File actions are free. A one-time Pro
purchase removes the limit. Conversions run locally. Licensing, purchases
and updates use Microsoft Store. Sharing and synced destinations may send
files to another service.

## Certification notes

WheelConvt uses runFullTrust for a Windows tray process, drag detection,
a configurable selection hotkey, Explorer interaction, local file operations
and launching restricted conversion workers. It does not require elevation.
Launch from Start and look in the notification area. Drag a local PNG in
Explorer, tap Shift and drop on JPG. Verify a new file appears. Undo from
the tray. Choose Plan and updates to check entitlement or retrieve updates.
Enable optional startup in Settings. Quit from the tray.

## Release acceptance

- On clean Windows 10 and 11 machines with x64 and ARM64, install without
  extra runtimes. Test Start, Explorer, conversion from the protected
  installation folder, sandbox restrictions and file actions. Verify that
  the isolated worker can load its libraries without changing package ACLs.
- Test free usage across restarts, exhaustion, mixed batches, cancellation,
  offline startup, checkout cancellation, purchase, restore, account switch,
  refund or revocation, missing catalog, and disconnected license refresh.
- Install an update through Store. Confirm settings, entitlement and count
  survive. Disable startup through Windows and verify it stays disabled.
  Quit, uninstall, then check for residual startup entries, worker profiles
  and app data. Repeat with a forced shutdown. Preserve user outputs.
- Complete the manual acceptance items in SPEC and the earlier reports.
  Keep media, unreviewed codecs and unsigned previews out of the listing.

Implementation references include Microsoft's [add-on ID mapping](https://learn.microsoft.com/en-us/uwp/api/windows.services.store.storelicense.inappoffertoken?view=winrt-28000),
[Store links](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-store-app),
[package signing](https://learn.microsoft.com/en-us/windows/msix/package/signing-package-overview)
and [order history](https://support.microsoft.com/en-us/accounts-billing/view-your-microsoft-store-order-history).
