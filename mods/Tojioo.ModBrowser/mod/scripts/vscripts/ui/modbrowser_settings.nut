global function ModBrowser_AddModSettings

void function ModBrowser_AddModSettings()
{
	ModSettings_AddModTitle( "ModBrowser" )

	ModSettings_AddModCategory( "General" )
	ModSettings_AddEnumSetting( "modbrowser_show_nsfw", "Show NSFW Mods", [ "#SETTING_OFF", "#SETTING_ON" ] )
	ModSettings_AddEnumSetting( "modbrowser_show_deprecated", "Show Deprecated Mods", [ "#SETTING_OFF", "#SETTING_ON" ] )
}
