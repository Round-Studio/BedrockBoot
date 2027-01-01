on run argv
    set mountPath to item 1 of argv
    set applicationName to item 2 of argv
    set mountedFolder to POSIX file mountPath as alias
    with timeout of 120 seconds
        tell application "Finder"
            open mountedFolder
            set installerWindow to container window of mountedFolder
            tell installerWindow
                set current view to icon view
                set toolbar visible to false
                set statusbar visible to false
                set bounds to {200, 120, 712, 502}
                set sidebar width to 0
                set viewOptions to icon view options
                tell viewOptions
                    set arrangement to not arranged
                    set icon size to 80
                    set text size to 13
                    set background picture to file ".background:background.tiff" of mountedFolder
                end tell
                set position of item (applicationName & ".app") to {152, 162}
                set position of item "Applications" to {360, 162}
            end tell
            set extension hidden of item (applicationName & ".app") of mountedFolder to true
            close installerWindow
            open mountedFolder
            update mountedFolder without registering applications
            delay 2
            close container window of mountedFolder
        end tell
    end timeout
end run
