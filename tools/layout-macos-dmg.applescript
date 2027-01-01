on run argv
    set mountPath to item 1 of argv
    set applicationName to item 2 of argv
    -- 768 x 540 artwork plus the 22-point Finder title bar.
    set installerBounds to {200, 120, 968, 682}
    set mountedFolder to POSIX file mountPath as alias
    set backgroundFile to POSIX file (mountPath & "/.background/background.tiff") as alias
    with timeout of 120 seconds
        tell application "Finder"
            open mountedFolder
            set installerWindow to container window of mountedFolder
            set current view of installerWindow to icon view
            set toolbar visible of installerWindow to false
            set statusbar visible of installerWindow to false
            set sidebar width of installerWindow to 0
            set bounds of installerWindow to installerBounds
            delay 1
            -- Keep the window in every object specifier; bare icon view options has no owner.
            set arrangement of icon view options of installerWindow to not arranged
            set icon size of icon view options of installerWindow to 120
            set text size of icon view options of installerWindow to 16
            set background picture of icon view options of installerWindow to backgroundFile
            set position of item (applicationName & ".app") of mountedFolder to {228, 243}
            set position of item "Applications" of mountedFolder to {540, 243}
            set extension hidden of item (applicationName & ".app") of mountedFolder to true
            set bounds of installerWindow to installerBounds
            close installerWindow
            open mountedFolder
            delay 1
            set installerWindow to container window of mountedFolder
            set toolbar visible of installerWindow to false
            set statusbar visible of installerWindow to false
            set sidebar width of installerWindow to 0
            set bounds of installerWindow to installerBounds
            update mountedFolder without registering applications
            delay 2
            if bounds of installerWindow is not installerBounds then
                error "Finder did not retain the installer window bounds." number -10000
            end if
            close installerWindow
        end tell
    end timeout
end run
