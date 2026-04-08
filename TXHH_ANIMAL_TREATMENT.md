- 1) App lauches a window with File menu

File Menu should have Load, Preferences, Exit

File->Load should let us pick a new data set from a .zip file, a directory, or a file.  If a directory, load all .xlsx from that directory.  If a .zip load all .xlsx from that zip.  If a file, use the directory of the file, and load it as if the directory would have loaded.  Save this choice in the preferences.

File->Preferences should allow the operator to view and edit the preferences, which to start only includes the location to load the data from.

Load and merge files that start with 'animal-population' in the filename as a baseline inventory of animals that we'll create treatment displays for.  Display a warning if the operator gives you multiple files.  Do this automatically if the preferences has a valid location saved.

- 2) Display some basic stats about the data in the animal-population*.xlsx file, such as number of animals, Available In-Shelter Cats XX/NN | Dogs XX/NN and Current Status (group all Foster except Underage).   Parse the datetime in the animal-population filename and provide a 'Based on ShelterLuv data as of YYYY-MM-DD'. Display also a table of the animals that can be sorted by clicking on a heading, filtered by right clicking on a cell or open a filter dialog by right clicking on a header. 

- 3) Provide subtle shading of the tables' odd rows.  Make the initial table in a tab named 'Animals' at the top, then make another tab named 'Treatments'.  Load all custom-report*.xlsx files in the selected directory, and process those into a single merged table.  Drop all rows which do not match an Animal ID in the animal-population file.  Highlight all Name/Species/Breed/Location fields which do not match the animal-population file.  Display a table of the treatments with the same shading, sorting, and filtering as the animal table.

- 4) Add standard logging to a logfile.  Add log level selection to the preferences and save them, enabling them on next run automatically.  Add logfile location selection to preferences and save that.  Add parameters for log levels including --debug to the app to save the messages.  Add 'info' level logging of how many records per custom-report* file are loaded.

- 5) Group all treatments by the condition that they treat such as "Flea/Tick", "Heartworm", "Rabies", "Bordatella", "DAPP", "FVRCP".  Look up treatments that aren't known.  If a treatment combines these (as is common for flea/tick and heartworm), then mark both conditions as treated.   Save this information to a configuration file and provide a preferences manager to edit this file.

- 6) In the preferences manager for treatments allow the operator to set the length of time until the next treatment, in weeks, for each treatment group.   Create a new tab called "Schedule" and have one record per animal with columns for the treatment groups.  Give a date for the last treatment in each group and color it Green if it is within the length of time allowed -1 week, yellow if it is 1 or 0 weeks away, and red if it is over.

- 7) Make a per-animal popup card/window that shows all the details from animal population in a nice format, a summary of the treatment with some backup (such as last three treatments for each).  Make any click on the name/animal name or animal ID from any page pop up this info.
