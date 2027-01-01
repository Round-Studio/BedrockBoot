on run argv
    set mountPath to item 1 of argv
    set applicationName to item 2 of argv
    set mountedFolder to POSIX file mountPath as alias
    set backgroundFile to POSIX file (mountPath & "/.background/background.tiff") as alias
    with timeout of 120 seconds
        tell application "Finder"
            open mountedFolder
            set installerWindow to container window of mountedFolder
            set current view of installerWindow to icon view
            set toolbar visible of installerWindow to false
            set statusbar visible of installerWindow to false
            set bounds of installerWindow to {200, 120, 712, 502}
            set sidebar width of installerWindow to 0
            delay 1
            -- Keep the window in every object specifier; bare icon view options has no owner.
            set arrangement of icon view options of installerWindow to not arranged
            set icon size of icon view options of installerWindow to 80
            set text size of icon view options of installerWindow to 13
            set background picture of icon view options of installerWindow to backgroundFile
            set position of item (applicationName & ".app") of mountedFolder to {152, 162}
            set position of item "Applications" of mountedFolder to {360, 162}
            set extension hidden of item (applicationName & ".app") of mountedFolder to true
            close installerWindow
            open mountedFolder
            update mountedFolder without registering applications
            delay 2
            close container window of mountedFolder
        end tell
    end timeout
end run
