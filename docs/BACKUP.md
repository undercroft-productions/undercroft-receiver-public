# Backup & restore

- **Export backup** writes one local `.ucrbackup` file. It includes the receiver state, app settings (including weather location if set), favorites, named setups, recent selections, scanner settings, data-feed preferences, and logbook. Local scheduled/receiver feed caches are not included.
- **Include my Airchecks** adds ordinary WAV recordings directly in the app's Airchecks folder. A shorter metadata-only backup keeps logbook entries but not their recording attachments. Backups are not encrypted.
- **Restore backup** requires you to disconnect first and asks before replacing settings/logbook. Included state files replace corresponding files; local state not in the backup remains. Incoming recordings are copied under new filenames; existing WAVs are not overwritten. Linked logbook entries point to their portable copies. Open the app again to read restored settings.
- A backup supports up to 500 recordings, 256 MiB per recording, 8 MiB per state file, and about 2 GiB total. If you have a larger collection, export state without Airchecks and keep those WAVs separately.
