<!-- SPDX-FileCopyrightText: 2026 Mátrix contributors -->
<!-- SPDX-License-Identifier: GPL-3.0-or-later -->

# Privacy

[Magyar változat](PRIVACY.hu.md)

Mátrix collects no data and sends nothing anywhere. It has no internet connection, no account, no advertising, no tracking and no statistics. Those who make the program see neither whether you use it nor what is in your files.

### What stays on your computer?

In the folder `%LOCALAPPDATA%\Matrix`, for your Windows account only:

- **your settings:** text size, colours, language, the names and places of the recent files, the orders of your own you have typed for sorting, your fill lists, and the words of the spelling: those you have called always right, your own replacements, and those whose correction you have taken back;
- **copies put by:** before the program first writes over a file, it puts the original by. It keeps the last 40. This can be turned off in the Settings;
- **a copy of your unsaved work,** in case the computer stops. It is deleted after saving or closing;
- **your permissions:** which macros and recordings you have allowed to run, and which were made at this computer. Not their text is kept here, only a fingerprint (a long number). What you allow macros that start by themselves, or for another workbook, is not kept here: it ends when the file is closed;
- **a list of errors,** when something unexpected has happened in the program. It may hold the names of files; the program sends it to nobody.

These copies also hold the content of your spreadsheets, without encryption. If others use the computer with your account, they can open them, too.

**If you give the file a password,** its copies are made with this password as well. Those made before stay without one: if need be, delete them from the folder of the kept copies. The program writes the password itself down nowhere, and knows it only while the file is open; so it cannot tell you a forgotten one.

**Spelling** is checked by Windows on this computer; the words are sent nowhere by the program, and are not added to the dictionary of Windows.

### What is in the saved file?

What you have written into it. Other data in an Excel file you opened (such as the name of its author) are left in it unchanged. If you send the file to someone, they can see these as well, and the hidden rows and sheets, too.

**A PDF** holds only what would get onto paper, the addresses of links, the names of the file and the sheets, and the time it was made. Your name, the name of the computer, hidden rows and what a camera wrote into a photograph (such as the place) are not in it.

**When a workbook takes numbers from another file as well,** the program reads that file only when you press its button, and shows the whole path before. Files on a network or on the internet are not touched, not even to see whether they are there. The numbers that were read get into the workbook, and so into the saved file.

### When does something leave the computer?

Only when you ask for it: when you click a link and answer the question with yes, your browser or mail program opens it. From then on the rules of that page apply. If you save the file into a folder that is synchronised with a cloud (OneDrive, for example), that service uploads it, not Mátrix.

### Deleting

Delete the folder of the program and the folder `%LOCALAPPDATA%\Matrix`. Your spreadsheets stay where you saved them.
