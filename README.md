# PitMaster
Order stacking desktop app for inhouse restaurant usage.

## Release History
- **v1.5.8.1** - Preserve order details when stacks lock and hide the Force lock button for already locked stacks; published as `publish_V1.5.8.1`.
- **v1.5.8.0** - Hard reset to the stable v1.5.7.0 baseline; removed experimental frozen-order snapshotting.
- **v1.5.7.1** - Committed latest publish bundle (`publish_V1.5.7.1`) containing the locked-stack ordering fix (locked stacks always last); also ensures watermark asset is included.
- **v1.5.7.0** - Active stack list now orders newest forming stacks first while pushing locked stacks to the bottom; active/scheduled panels resized (2:1) and scheduled orders render in a two-column layout; watermark loads from assets/PitStopLogo.png when present.
- **v1.5.6.0** - Restored active/scheduled panels after layout tweaks and bundled PitStop watermark asset.
- **v1.5.5.0** - Added stacked watermark handling and ensured single-file publishes include assets.

Publish artifacts remain under `publish_V*` folders for each build.

