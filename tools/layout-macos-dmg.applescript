on run argv
    set mountPath to item 1 of argv
    set applicationName to item 2 of argv
    -- 768 x 540 artwork plus the 22-point Finder title bar.
    set installerBounds to {200, 120, 968, 682}
    set mountedFolder to POSIX file mountPath as alias
    set backgroundFile to POSIX file (mountPath & "/.background/background.tiff") as alias
    with timeout of 120 seconds
        tell application "Finder"
            set targetDisk to disk (name of (info for mountedFolder))
            open targetDisk
            delay 1
            set installerWindow to container window of targetDisk
            set current view of installerWindow to icon view
            try
                set toolbar visible of installerWindow to false
            end try
            try
                set statusbar visible of installerWindow to false
            end try
            try
                set sidebar width of installerWindow to 0
            end try
            set bounds of installerWindow to installerBounds
            delay 1
            -- Keep the window in every object specifier; bare icon view options has no owner.
            set arrangement of icon view options of installerWindow to not arranged
            set icon size of icon view options of installerWindow to 120
            set text size of icon view options of installerWindow to 16
            set background picture of icon view options of installerWindow to backgroundFile
            set position of item (applicationName & ".app") of targetDisk to {228, 243}
            set position of item "Applications" of targetDisk to {540, 243}
            try
                set extension hidden of item (applicationName & ".app") of targetDisk to true
            end try
            update targetDisk without registering applications
            delay 3
            close installerWindow
            delay 2
        end tell
    end timeout
end run
