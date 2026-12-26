# Feature gap register and roadmap

Scores are judgments for prioritization, with maximum 100. Components in order are user value 25, competitive advantage 20, feasibility 15, safety 15, licensing 10, maintainability 10 and efficiency 5. High risk can block a proposal at any score. Effort is an estimate for one experienced engineer, excluding owner approval and hardware availability.

## P0 · Device identity and interruption tests (92/100)

- Current state Partial physical evidence.
- User value High. Competitive advantage High. Feasibility Medium.
- Safety risk High. Licensing risk Low. Performance impact Low.
- Dependencies Windows and Linux storage APIs. Both platforms require separate validation where system APIs differ.
- Effort 2–4 weeks. Suggested release 1.4.x.
- Acceptance Virtual hot swap and duplicate serial tests, then backed-up physical media.
- Score components 24 + 18 + 12 + 14 + 10 + 9 + 5.

## P0 · Release provenance enforcement (88/100)

- Current state Workflow and manual checks.
- User value High. Competitive advantage High. Feasibility Medium.
- Safety risk High. Licensing risk Low. Performance impact Low.
- Dependencies .NET verifier and release CI. Both platforms require separate validation where system APIs differ.
- Effort 2–3 weeks. Suggested release 1.4.x.
- Acceptance Reject wrong signer, revision, expiry, downgrade and tampered metadata.
- Score components 23 + 17 + 12 + 14 + 9 + 9 + 4.

## P0 · Package and license inventory (90/100)

- Current state NuGet and notices partial.
- User value High. Competitive advantage Medium. Feasibility High.
- Safety risk High. Licensing risk High. Performance impact Low.
- Dependencies Build pipeline and third-party notices. Both platforms require separate validation where system APIs differ.
- Effort 1–2 weeks. Suggested release 1.4.x.
- Acceptance Reconcile package files and dependency notices to pinned sources.
- Score components 23 + 15 + 14 + 15 + 10 + 9 + 4.

## P0 · Filesystem fault injection (91/100)

- Current state Unit and virtual tests partial.
- User value High. Competitive advantage High. Feasibility High.
- Safety risk High. Licensing risk Low. Performance impact Low.
- Dependencies Temporary file and virtual disk fixtures. Both platforms require separate validation where system APIs differ.
- Effort 1–2 weeks. Suggested release 1.4.x.
- Acceptance Cancel at each write and rename, preserve user files and stop safely.
- Score components 23 + 16 + 14 + 15 + 10 + 9 + 4.

## P1 · Health report with evidence states (84/100)

- Current state Partial sensors.
- User value High. Competitive advantage High. Feasibility Medium.
- Safety risk High. Licensing risk Medium. Performance impact Low.
- Dependencies OS APIs and optional smartctl. Both platforms require separate validation where system APIs differ.
- Effort 2–4 weeks. Suggested release 1.4.x.
- Acceptance Display unavailable, unsupported and failed separately on bridge fixtures.
- Score components 22 + 17 + 12 + 13 + 8 + 8 + 4.

## P1 · Toolkit manifest validation (90/100)

- Current state Partial shared path validation.
- User value High. Competitive advantage Medium. Feasibility High.
- Safety risk High. Licensing risk Low. Performance impact Low.
- Dependencies ToolkitPaths and manifest parser. Both platforms require separate validation where system APIs differ.
- Effort 1–2 weeks. Suggested release 1.4.x.
- Acceptance Reject reserved paths, links and ambiguous entries across platforms.
- Score components 22 + 14 + 14 + 15 + 10 + 10 + 5.

## P1 · Benchmark profiles and history (81/100)

- Current state File benchmark exists.
- User value High. Competitive advantage High. Feasibility Medium.
- Safety risk Medium. Licensing risk Medium. Performance impact Medium.
- Dependencies Shared file engine and results store. Both platforms require separate validation where system APIs differ.
- Effort 3–5 weeks. Suggested release 1.4.x if tested.
- Acceptance Report block size, elapsed time, cache warning and comparable profiles.
- Score components 21 + 17 + 11 + 11 + 9 + 8 + 4.

## P1 · Progress and target clarity (88/100)

- Current state Dialogs and progress exist.
- User value High. Competitive advantage Medium. Feasibility High.
- Safety risk High. Licensing risk Low. Performance impact Low.
- Dependencies WPF and Avalonia views. Both platforms require separate validation where system APIs differ.
- Effort 1–2 weeks. Suggested release 1.4.x.
- Acceptance Keyboard-only and screen-reader task tests with empty and changed targets.
- Score components 22 + 15 + 14 + 14 + 10 + 9 + 4.

## P1 · Toolkit backup and migration (89/100)

- Current state Partial export and layout.
- User value High. Competitive advantage High. Feasibility High.
- Safety risk High. Licensing risk Low. Performance impact Low.
- Dependencies Ownership ledger and manifests. Both platforms require separate validation where system APIs differ.
- Effort 2–3 weeks. Suggested release 1.4.x.
- Acceptance Round-trip configuration without copying private files or executable payloads.
- Score components 22 + 16 + 14 + 14 + 10 + 9 + 4.

## P2 · Verified image writer (77/100)

- Current state No independent writer verified.
- User value High. Competitive advantage High. Feasibility Medium.
- Safety risk High. Licensing risk High. Performance impact Medium.
- Dependencies Separate privileged helper and image format validation. Both platforms require separate validation where system APIs differ.
- Effort 6–10 weeks. Suggested release 1.5.x.
- Acceptance Virtual readback, power loss, identity change and source digest tests.
- Score components 23 + 17 + 10 + 9 + 8 + 7 + 3.

## P2 · Read-only image inspection (76/100)

- Current state Missing general image inspection.
- User value Medium. Competitive advantage Medium. Feasibility High.
- Safety risk High. Licensing risk Medium. Performance impact Medium.
- Dependencies Reviewed parser and bounded extraction. Both platforms require separate validation where system APIs differ.
- Effort 3–5 weeks. Suggested release 1.5.x.
- Acceptance Fuzz malformed images and bound memory and extraction paths.
- Score components 18 + 13 + 13 + 13 + 8 + 8 + 3.

## P2 · Resumable backup images (71/100)

- Current state Missing.
- User value High. Competitive advantage High. Feasibility Low.
- Safety risk Medium. Licensing risk High. Performance impact High.
- Dependencies Image format, mapfiles and separate destination. Both platforms require separate validation where system APIs differ.
- Effort 8–12 weeks. Suggested release 1.5.x research.
- Acceptance Validate source identity, destination space, read errors and resumable manifests.
- Score components 22 + 17 + 8 + 8 + 7 + 6 + 3.

## P2 · Virtual boot validation (73/100)

- Current state Missing.
- User value Medium. Competitive advantage High. Feasibility Medium.
- Safety risk High. Licensing risk Medium. Performance impact Medium.
- Dependencies Optional hypervisor and test images. Both platforms require separate validation where system APIs differ.
- Effort 4–6 weeks. Suggested release 1.5.x.
- Acceptance Record firmware, image hash and observed boot outcome without claiming physical compatibility.
- Score components 17 + 16 + 10 + 12 + 8 + 7 + 3.

## P3 · Recovery and carving engine (54/100)

- Current state External tools only.
- User value High. Competitive advantage Medium. Feasibility Low.
- Safety risk Low. Licensing risk High. Performance impact High.
- Dependencies Filesystem specialists and extensive test corpus. Both platforms require separate validation where system APIs differ.
- Effort Months, discovery first. Suggested release Future major.
- Acceptance Require independent recovery accuracy and corrupted-image tests.
- Score components 20 + 12 + 5 + 5 + 5 + 5 + 2.

## P3 · General partition editor (48/100)

- Current state Missing general editor.
- User value Medium. Competitive advantage Medium. Feasibility Low.
- Safety risk Low. Licensing risk High. Performance impact High.
- Dependencies Privileged storage service and filesystem libraries. Both platforms require separate validation where system APIs differ.
- Effort Months, discovery first. Suggested release Future major.
- Acceptance Independent safety review and disposable media matrix.
- Score components 17 + 10 + 5 + 4 + 6 + 4 + 2.

## Release sequence

1. Weeks 1–2 after staffing — close P0 path and provenance tests, inventory package contents and reconcile notices. Start virtual fault injection.
2. Weeks 3–4 — finish device-change tests and owner-assisted physical certification. Validate installation and rollback on an isolated desktop. Resolve signing and source provenance decisions.
3. Weeks 5–7 — deliver selected P1 health, progress and toolkit improvements behind tests. Benchmark only comparable profiles. Review scope at the end of each week.
4. Release gate — all P0 tests pass, no unresolved critical safety or license issues, signed or explicitly approved unsigned distribution, verified package digest and provenance, coordinated website and Kayla review. Defer P1 items that miss their acceptance criteria.

Keep raw imaging, restoration, partition editing and recovery experimental until independent safety and licensing reviews pass. Avoid shipping unlicensed commercial tools, bundled Windows media or unattended raw writes. The schedule is a planning estimate and does not guarantee hardware availability.

