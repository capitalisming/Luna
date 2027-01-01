# 0005 · Local data

Accepted. A small preferences object and up to 128 profiles need no database. Use JSON schema 2, a temporary file, atomic replacement and one backup. Version 1 migrates without old placement. Corruption tries the backup, then defaults. Preserve unreadable or newer schema files. Names are local user input and never logged. No multi-process editing or synchronization.
