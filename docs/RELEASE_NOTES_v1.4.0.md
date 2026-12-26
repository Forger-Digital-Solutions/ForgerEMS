# ForgerEMS v1.4.0 development notes

The Windows Full Rebuild dialog supports a toolkit-only plan and a separate entire-device erase. Toolkit-only rebuild uses the ownership ledger and checks the selected volume before applying a plan. Review all conflicts before proceeding.

Whole-device erase requires a unique disk identity, administrator rights, the disk-specific phrase and a final confirmation. Check the drive again in Ventoy before using its installer. The Linux application retains its existing USB capabilities.

## Known limits

This development build has no physical erase certification. Use a separate backed-up test device for evaluation. A failed or interrupted erase can leave a disk without a usable volume. Preserve a verified backup before attempting a rebuild.

## Upgrading

Keep the prior installer and a copy of the toolkit and settings. Close the application before upgrading. Restoring an older application cannot restore erased files.
