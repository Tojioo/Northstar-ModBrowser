// Based on menu_ns_modmenu.nut from R2Northstar/NorthstarMods, Copyright (c) 2021 R2Northstar, MIT License (full text in LICENSE under THIRD-PARTY NOTICES).
// Changes Copyright (c) 2026 Tojioo, ANC-SA-2.0.
untyped

global function ModBrowser_AddMenu
global function ModBrowser_AddModsFooter

const int PANELS_LEN = 15
const string OWN_MOD_NAME = "Tojioo.ModBrowser"

enum ePackageState
{
	NOT_INSTALLED,
	INSTALLED,
	UPDATE_AVAILABLE
}

enum ePluginState
{
	MISSING,
	CHECKING,
	READY,
	NOT_ANSWERING,
	VERSION_MISMATCH
}

struct
{
	int deltaX = 0
	int deltaY = 0
} mouseDeltaBuffer

struct
{
	var menu
	array<var> panels
	array<ModBrowserPackage> shown
	int scrollOffset = 0
	string selected = ""
	table<string, string> installed
	string lastMessage = ""
	int pluginState
	string pluginVersion = ""
	bool isOpen = false
	bool retrying = false
} file

void function ModBrowser_AddMenu()
{
	AddMenu( "ModBrowserMenu", $"resource/ui/menus/modbrowser.menu", InitModBrowserMenu )
}

void function ModBrowser_AddModsFooter()
{
	AddMenuFooterOption( GetMenu( "ModListMenu" ), BUTTON_Y, PrependControllerPrompts( BUTTON_Y, "Browse Thunderstore" ), "Browse Thunderstore", OpenModBrowser )
}

// Replacing instead of stacking runs the Mods menu's close handler, which frees its mouse wheel callbacks
void function OpenModBrowser( var button )
{
	AdvanceMenu( GetMenu( "ModBrowserMenu" ), true )
}

void function OnModBrowserNavigateBack()
{
	AdvanceMenu( GetMenu( "ModListMenu" ), true )
}

void function InitModBrowserMenu()
{
	file.menu = GetMenu( "ModBrowserMenu" )
	file.panels = GetElementsByClassname( file.menu, "ModSelectorPanel" )

	RuiSetFloat( Hud_GetRui( Hud_GetChild( file.menu, "ModEnabledBar" ) ), "basicImageAlpha", 0.8 )

	foreach ( var panel in file.panels )
	{
		var button = Hud_GetChild( panel, "BtnMod" )
		AddButtonEventHandler( button, UIE_GET_FOCUS, OnPackageButtonFocused )
		AddButtonEventHandler( button, UIE_CLICK, OnPackageButtonFocused )
	}

	AddMouseMovementCaptureHandler( Hud_GetChild( file.menu, "MouseMovementCapture" ), UpdateMouseDeltaBuffer )

	AddMenuEventHandler( file.menu, eUIEvent.MENU_OPEN, OnModBrowserOpened )
	AddMenuEventHandler( file.menu, eUIEvent.MENU_CLOSE, OnModBrowserClosed )
	AddMenuEventHandler( file.menu, eUIEvent.MENU_NAVIGATE_BACK, OnModBrowserNavigateBack )

	AddButtonEventHandler( Hud_GetChild( file.menu, "BtnModListUpArrow" ), UIE_CLICK, OnUpArrowSelected )
	AddButtonEventHandler( Hud_GetChild( file.menu, "BtnModListDownArrow" ), UIE_CLICK, OnDownArrowSelected )

	AddButtonEventHandler( Hud_GetChild( file.menu, "BtnPackageSearch" ), UIE_CHANGE, OnFiltersChange )
	AddButtonEventHandler( Hud_GetChild( file.menu, "SwtBtnCategory" ), UIE_CHANGE, OnFiltersChange )
	AddButtonEventHandler( Hud_GetChild( file.menu, "SwtBtnSort" ), UIE_CHANGE, OnFiltersChange )
	AddButtonEventHandler( Hud_GetChild( file.menu, "BtnFiltersClear" ), UIE_CLICK, OnFiltersClear )
	AddButtonEventHandler( Hud_GetChild( file.menu, "BtnRetry" ), UIE_CLICK, OnRetryPressed )
	AddButtonEventHandler( Hud_GetChild( file.menu, "BtnPackagePage" ), UIE_CLICK, OnPackagePagePressed )
	AddButtonEventHandler( Hud_GetChild( file.menu, "BtnInstall" ), UIE_CLICK, OnInstallPressed )
	AddButtonEventHandler( Hud_GetChild( file.menu, "BtnUninstall" ), UIE_CLICK, OnUninstallPressed )

	AddMenuFooterOption( file.menu, BUTTON_B, "#B_BUTTON_BACK", "#BACK" )
	AddMenuFooterOption( file.menu, BUTTON_X, PrependControllerPrompts( BUTTON_X, "#RELOAD_MODS" ), "#RELOAD_MODS", OnReloadPressed )

	// Switch buttons show a stray RUI text otherwise
	RuiSetString( Hud_GetRui( Hud_GetChild( file.menu, "SwtBtnCategory" ) ), "buttonText", "" )
	RuiSetString( Hud_GetRui( Hud_GetChild( file.menu, "SwtBtnSort" ) ), "buttonText", "" )
}

void function OnModBrowserOpened()
{
	RegisterButtonPressedCallback( MOUSE_WHEEL_UP, OnScrollUp )
	RegisterButtonPressedCallback( MOUSE_WHEEL_DOWN, OnScrollDown )
	file.isOpen = true
	SetPluginState( IsPluginLoaded() ? ePluginState.CHECKING : ePluginState.MISSING )
	LoadCatalog()
	RequestStatus()
}

void function OnModBrowserClosed()
{
	file.isOpen = false

	try
	{
		DeregisterButtonPressedCallback( MOUSE_WHEEL_UP, OnScrollUp )
		DeregisterButtonPressedCallback( MOUSE_WHEEL_DOWN, OnScrollDown )
	}
	catch ( ex )
	{
	}
}

// CATALOG

void function LoadCatalog()
{
	HideAllPanels()
	SetListStatus( "Loading Thunderstore...", false )
	ModBrowser_LoadCatalog( OnCatalogLoaded )
}

void function OnCatalogLoaded( string error )
{
	if ( error != "" )
	{
		SetListStatus( error, true )
		return
	}

	Refresh()
}

void function OnRetryPressed( var button )
{
	LoadCatalog()
}

void function SetListStatus( string text, bool showRetry )
{
	var label = Hud_GetChild( file.menu, "LabelListStatus" )
	var retry = Hud_GetChild( file.menu, "BtnRetry" )
	Hud_SetText( label, text )
	Hud_SetVisible( label, text != "" )
	Hud_SetVisible( retry, showRetry )
	Hud_SetEnabled( retry, showRetry )
}

// FILTERS

void function Refresh()
{
	UpdateList()

	if ( !IsShown( file.selected ) )
	{
		file.selected = ""
		file.lastMessage = ""
	}

	ShowDetails()
}

void function UpdateList()
{
	FilterPackages()

	if ( ModBrowser_GetCatalog().len() > 0 )
		SetListStatus( file.shown.len() == 0 ? "No packages match the filters." : "", false )

	ValidateScrollOffset()
}

void function OnFiltersChange( var button )
{
	file.scrollOffset = 0
	Refresh()
}

void function OnFiltersClear( var button )
{
	Hud_SetText( Hud_GetChild( file.menu, "BtnPackageSearch" ), "" )
	SetConVarInt( "modbrowser_category", 0 )
	SetConVarInt( "modbrowser_sort", 0 )
	OnFiltersChange( null )
}

void function FilterPackages()
{
	string term = Hud_GetUTF8Text( Hud_GetChild( file.menu, "BtnPackageSearch" ) ).tolower()
	string category = CategoryName( GetConVarInt( "modbrowser_category" ) )

	file.shown.clear()
	foreach ( ModBrowserPackage package in ModBrowser_GetCatalog() )
	{
		if ( IsHidden( package ) )
			continue

		// The full name is Owner-Name, so one search covers owner and name
		if ( term.len() > 0 && package.fullName.tolower().find( term ) == null )
			continue

		if ( category != "" && !package.categories.contains( category ) )
			continue

		file.shown.append( package )
	}

	switch ( GetConVarInt( "modbrowser_sort" ) )
	{
		case 1:
			file.shown.sort( SortByLastUpdated )
			break

		case 2:
			file.shown.sort( SortByName )
			break

		default:
			file.shown.sort( SortByDownloads )
	}
}

bool function IsHidden( ModBrowserPackage package )
{
	// Installed mods stay listed, or they couldn't be uninstalled here
	if ( package.fullName in file.installed )
		return false

	if ( package.isNsfw && !GetConVarBool( "modbrowser_show_nsfw" ) )
		return true

	return package.isDeprecated && !GetConVarBool( "modbrowser_show_deprecated" )
}

bool function IsShown( string fullName )
{
	foreach ( ModBrowserPackage package in file.shown )
	{
		if ( package.fullName == fullName )
			return true
	}

	return false
}

// Indices match the list of SwtBtnCategory in modbrowser.menu
string function CategoryName( int index )
{
	array<string> names = [ "", "Client-side", "Server-side", "Skins", "Models", "Maps", "Custom Menus" ]
	return index > 0 && index < names.len() ? names[ index ] : ""
}

int function SortByDownloads( ModBrowserPackage a, ModBrowserPackage b )
{
	return b.downloads - a.downloads
}

// Dates are YYYY-MM-DD, so text order is date order
int function SortByLastUpdated( ModBrowserPackage a, ModBrowserPackage b )
{
	if ( a.dateUpdated == b.dateUpdated )
		return 0

	return a.dateUpdated > b.dateUpdated ? -1 : 1
}

int function SortByName( ModBrowserPackage a, ModBrowserPackage b )
{
	string nameA = a.name.tolower()
	string nameB = b.name.tolower()
	if ( nameA == nameB )
		return 0

	return nameA < nameB ? -1 : 1
}

// LIST

void function HideAllPanels()
{
	foreach ( var panel in file.panels )
	{
		Hud_SetEnabled( panel, false )
		Hud_SetVisible( panel, false )
	}
}

void function DisplayPanels()
{
	foreach ( int i, var panel in file.panels )
	{
		int index = file.scrollOffset + i
		if ( index >= file.shown.len() )
		{
			Hud_SetEnabled( panel, false )
			Hud_SetVisible( panel, false )
			continue
		}

		ModBrowserPackage package = file.shown[ index ]
		var button = Hud_GetChild( panel, "BtnMod" )
		Hud_SetEnabled( button, true )
		Hud_SetVisible( button, true )
		Hud_SetText( button, package.fullName )

		Hud_SetVisible( Hud_GetChild( panel, "Header" ), false )
		Hud_SetVisible( Hud_GetChild( panel, "BottomLine" ), false )
		Hud_SetVisible( Hud_GetChild( panel, "WarningImage" ), false )
		SetStateVisuals( panel, package )

		Hud_SetEnabled( panel, true )
		Hud_SetVisible( panel, true )
	}
}

void function SetStateVisuals( var panel, ModBrowserPackage package )
{
	var box = Hud_GetChild( panel, "ControlBox" )
	var image = Hud_GetChild( panel, "EnabledImage" )

	int state = PackageState( package )
	if ( state == ePackageState.NOT_INSTALLED )
	{
		Hud_SetVisible( box, false )
		Hud_SetVisible( image, false )
		return
	}

	vector color = StateColor( state )
	RuiSetFloat3( Hud_GetRui( box ), "basicImageColor", color )
	RuiSetImage( Hud_GetRui( image ), "basicImage", $"rui/menu/common/merit_state_success" )
	RuiSetFloat3( Hud_GetRui( image ), "basicImageColor", color )
	Hud_SetVisible( box, true )
	Hud_SetVisible( image, true )
}

int function PackageState( ModBrowserPackage package )
{
	if ( !( package.fullName in file.installed ) )
		return ePackageState.NOT_INSTALLED

	if ( ModBrowser_CompareVersions( file.installed[ package.fullName ], package.version ) < 0 )
		return ePackageState.UPDATE_AVAILABLE

	return ePackageState.INSTALLED
}

vector function StateColor( int state )
{
	return state == ePackageState.UPDATE_AVAILABLE ? < 1.0, 0.8, 0.0 > : < 0.0, 1.0, 0.0 >
}

// DETAILS

void function OnPackageButtonFocused( var button )
{
	int index = int( Hud_GetScriptID( Hud_GetParent( button ) ) ) - 1 + file.scrollOffset
	if ( index >= file.shown.len() )
		return

	if ( file.selected != file.shown[ index ].fullName )
		file.lastMessage = ""

	file.selected = file.shown[ index ].fullName
	ShowDetails()
}

ModBrowserPackage ornull function FindPackage( string fullName )
{
	foreach ( ModBrowserPackage package in ModBrowser_GetCatalog() )
	{
		if ( package.fullName == fullName )
			return package
	}

	return null
}

void function ShowDetails()
{
	var rui = Hud_GetRui( Hud_GetChild( file.menu, "LabelDetails" ) )
	var bar = Hud_GetChild( file.menu, "ModEnabledBar" )
	var page = Hud_GetChild( file.menu, "BtnPackagePage" )

	ModBrowserPackage ornull selected = FindPackage( file.selected )
	if ( selected == null )
	{
		RuiSetString( rui, "headerText", "" )
		RuiSetString( rui, "messageText", "" )
		Hud_SetVisible( bar, false )
		Hud_SetVisible( page, false )
		UpdateActionButtons()
		return
	}

	ModBrowserPackage package = expect ModBrowserPackage( selected )

	// Skips the fade-in animation of the details panel
	RuiSetGameTime( rui, "startTime", -99999.99 )
	RuiSetString( rui, "headerText", package.name )
	RuiSetString( rui, "messageText", FormatDetails( package ) )

	int state = PackageState( package )
	Hud_SetVisible( bar, state != ePackageState.NOT_INSTALLED )
	RuiSetFloat3( Hud_GetRui( bar ), "basicImageColor", StateColor( state ) )

	Hud_SetVisible( page, true )
	Hud_SetEnabled( page, true )
	UpdateActionButtons()
}

string function FormatDetails( ModBrowserPackage package )
{
	string text = "By " + package.owner + "\n"

	if ( package.isDeprecated )
		text += "Deprecated\n"

	if ( package.isNsfw )
		text += "NSFW\n"

	if ( file.pluginState == ePluginState.MISSING )
	{
		text += format( "Version %s\n", package.version )
		text += "Installed version unknown without the plugin.\n"
	}
	else if ( package.fullName in file.installed )
	{
		string installedVersion = file.installed[ package.fullName ]
		if ( ModBrowser_CompareVersions( installedVersion, package.version ) < 0 )
			text += format( "Version %s installed, %s available\n", installedVersion, package.version )
		else
			text += format( "Version %s installed\n", installedVersion )
	}
	else
	{
		text += format( "Version %s\n", package.version )
	}

	text += format( "%i downloads, updated %s\n", package.downloads, package.dateUpdated )

	if ( package.categories.len() > 0 )
		text += "Categories: " + JoinStrings( package.categories ) + "\n"

	if ( package.dependencies.len() > 0 )
		text += "Dependencies: " + JoinStrings( package.dependencies ) + "\n"

	text += "\n" + package.description

	if ( file.lastMessage != "" )
		text += "\n\n" + file.lastMessage

	return text
}

string function JoinStrings( array<string> parts )
{
	string joined = ""
	foreach ( int i, string part in parts )
		joined += ( i == 0 ? "" : ", " ) + part

	return joined
}

void function OnPackagePagePressed( var button )
{
	ModBrowserPackage ornull selected = FindPackage( file.selected )
	if ( selected != null )
		LaunchExternalWebBrowser( expect ModBrowserPackage( selected ).pageUrl, WEBBROWSER_FLAG_FORCEEXTERNAL )
}

// PLUGIN

bool function IsPluginLoaded()
{
	// Northstar defines MODBROWSER from PluginDependencies in mod.json, 1 only while ModBrowserPlugin.dll is loaded
	#if MODBROWSER
		return true
	#else
		return false
	#endif
}

string function ModVersion()
{
	foreach ( ModInfo mod in NSGetModsInformation() )
	{
		if ( mod.name == OWN_MOD_NAME && mod.enabled )
			return mod.version
	}

	return ""
}

void function SetPluginState( int state )
{
	file.pluginState = state

	if ( state == ePluginState.NOT_ANSWERING && !file.retrying )
		thread RetryStatus()

	UpdatePluginStatus()
	ShowDetails()
}

void function UpdatePluginStatus()
{
	var label = Hud_GetChild( file.menu, "LabelPluginStatus" )
	string text = PluginStatusText()
	Hud_SetText( label, text )
	Hud_SetVisible( label, text != "" )
}

string function PluginStatusText()
{
	switch ( file.pluginState )
	{
		case ePluginState.MISSING:
			return "ModBrowserPlugin.dll not loaded. Reinstall Tojioo-ModBrowser, then restart the game."

		case ePluginState.CHECKING:
			return "Reading installed packages..."

		case ePluginState.NOT_ANSWERING:
			return "ModBrowser plugin is not answering."

		case ePluginState.VERSION_MISMATCH:
			return format( "ModBrowser plugin %s differs from the mod %s. Restart the game.", file.pluginVersion, ModVersion() )
	}

	return ""
}

void function RequestStatus()
{
	if ( file.pluginState == ePluginState.MISSING || ModBrowser_IsRequestRunning() )
		return

	ModBrowser_SendRequest( "status", "", 2, OnStatusResponse )
}

void function RetryStatus()
{
	file.retrying = true

	while ( true )
	{
		wait 5

		if ( !file.isOpen || file.pluginState != ePluginState.NOT_ANSWERING )
			break

		RequestStatus()
	}

	file.retrying = false
}

void function OnStatusResponse( ModBrowserResponse response )
{
	if ( response.answered )
		ApplyResponse( response )
	else
		SetPluginState( ePluginState.NOT_ANSWERING )
}

void function ApplyResponse( ModBrowserResponse response )
{
	file.installed = response.installed
	file.pluginVersion = response.version
	SetPluginState( response.version == ModVersion() ? ePluginState.READY : ePluginState.VERSION_MISMATCH )
	UpdateList()
}

bool function CanAct()
{
	return file.pluginState == ePluginState.READY && !ModBrowser_IsRequestRunning()
}

void function UpdateActionButtons()
{
	var install = Hud_GetChild( file.menu, "BtnInstall" )
	var uninstall = Hud_GetChild( file.menu, "BtnUninstall" )

	// Without the plugin the installed versions are unknown, so neither action fits
	ModBrowserPackage ornull selected = FindPackage( file.selected )
	if ( selected == null || file.pluginState == ePluginState.MISSING )
	{
		Hud_SetVisible( install, false )
		Hud_SetVisible( uninstall, false )
		return
	}

	int state = PackageState( expect ModBrowserPackage( selected ) )
	bool canAct = CanAct()

	Hud_SetText( install, state == ePackageState.UPDATE_AVAILABLE ? "Update" : "Install" )
	Hud_SetVisible( install, state != ePackageState.INSTALLED )
	Hud_SetEnabled( install, canAct )

	Hud_SetVisible( uninstall, state != ePackageState.NOT_INSTALLED )
	Hud_SetEnabled( uninstall, canAct )
}

void function OnInstallPressed( var button )
{
	ModBrowserPackage ornull selected = FindPackage( file.selected )
	if ( selected == null || !CanAct() )
		return

	ModBrowserPackage package = expect ModBrowserPackage( selected )
	bool update = PackageState( package ) == ePackageState.UPDATE_AVAILABLE
	file.lastMessage = ( update ? "Updating " : "Installing " ) + package.fullName + "..."
	ModBrowser_SendRequest( update ? "update" : "install", package.fullName, 120, OnActionResponse )
	ShowDetails()
}

void function OnUninstallPressed( var button )
{
	ModBrowserPackage ornull selected = FindPackage( file.selected )
	if ( selected == null || !CanAct() )
		return

	ModBrowserPackage package = expect ModBrowserPackage( selected )
	file.lastMessage = "Removing " + package.fullName + "..."
	ModBrowser_SendRequest( "uninstall", package.fullName, 10, OnActionResponse )
	ShowDetails()
}

void function OnActionResponse( ModBrowserResponse response )
{
	file.lastMessage = response.message

	if ( response.answered )
	{
		ApplyResponse( response )
		return
	}

	// The action may still have finished, so the status answer decides what is installed
	SetPluginState( ePluginState.NOT_ANSWERING )
	RequestStatus()
}

void function OnReloadPressed( var button )
{
	ReloadMods()
}

// SLIDER

void function UpdateMouseDeltaBuffer( int x, int y )
{
	mouseDeltaBuffer.deltaX = x
	mouseDeltaBuffer.deltaY = y

	UpdateListSliderHeight()
	SliderBarUpdate()
}

void function SliderBarUpdate()
{
	if ( file.shown.len() <= PANELS_LEN )
		return

	var sliderButton = Hud_GetChild( file.menu, "BtnModListSlider" )
	var sliderPanel = Hud_GetChild( file.menu, "BtnModListSliderPanel" )
	var movementCapture = Hud_GetChild( file.menu, "MouseMovementCapture" )

	Hud_SetFocused( sliderButton )

	float minYPos = -40.0 * ( GetScreenSize()[ 1 ] / 1080.0 )
	float maxHeight = 604.0 * ( GetScreenSize()[ 1 ] / 1080.0 )
	float maxYPos = minYPos - ( maxHeight - Hud_GetHeight( sliderPanel ) )
	float useableSpace = ( maxHeight - Hud_GetHeight( sliderPanel ) )

	// Hud_GetPos returns an untyped array, so typed locals don't compile here
	local pos = Hud_GetPos( sliderButton )[ 1 ]
	local newPos = pos - mouseDeltaBuffer.deltaY

	if ( newPos < maxYPos )
		newPos = maxYPos
	if ( newPos > minYPos )
		newPos = minYPos

	Hud_SetPos( sliderButton, 2, newPos )
	Hud_SetPos( sliderPanel, 2, newPos )
	Hud_SetPos( movementCapture, 2, newPos )

	file.scrollOffset = -int( ( ( newPos - minYPos ) / useableSpace ) * ( file.shown.len() - PANELS_LEN ) )
	DisplayPanels()
}

void function UpdateListSliderPosition()
{
	var sliderButton = Hud_GetChild( file.menu, "BtnModListSlider" )
	var sliderPanel = Hud_GetChild( file.menu, "BtnModListSliderPanel" )
	var movementCapture = Hud_GetChild( file.menu, "MouseMovementCapture" )

	float minYPos = -40.0 * ( GetScreenSize()[ 1 ] / 1080.0 )
	float jump = minYPos

	if ( file.shown.len() > PANELS_LEN )
	{
		float useableSpace = ( 604.0 * ( GetScreenSize()[ 1 ] / 1080.0 ) - Hud_GetHeight( sliderPanel ) )
		jump = minYPos - ( useableSpace / ( float( file.shown.len() ) - float( PANELS_LEN ) ) * file.scrollOffset )
	}

	if ( jump > minYPos )
		jump = minYPos

	Hud_SetPos( sliderButton, 2, jump )
	Hud_SetPos( sliderPanel, 2, jump )
	Hud_SetPos( movementCapture, 2, jump )
}

void function UpdateListSliderHeight()
{
	var sliderButton = Hud_GetChild( file.menu, "BtnModListSlider" )
	var sliderPanel = Hud_GetChild( file.menu, "BtnModListSliderPanel" )
	var movementCapture = Hud_GetChild( file.menu, "MouseMovementCapture" )

	float maxHeight = 604.0 * ( GetScreenSize()[ 1 ] / 1080.0 )
	float minHeight = 80.0 * ( GetScreenSize()[ 1 ] / 1080.0 )
	float height = maxHeight

	if ( file.shown.len() > PANELS_LEN )
		height = maxHeight * ( float( PANELS_LEN ) / float( file.shown.len() ) )

	if ( height < minHeight )
		height = minHeight

	Hud_SetHeight( sliderButton, height )
	Hud_SetHeight( sliderPanel, height )
	Hud_SetHeight( movementCapture, height )
}

void function OnScrollDown( var button )
{
	file.scrollOffset += 5
	Hud_SetFocused( Hud_GetChild( file.menu, "BtnModListSlider" ) )
	ValidateScrollOffset()
}

void function OnScrollUp( var button )
{
	file.scrollOffset -= 5
	Hud_SetFocused( Hud_GetChild( file.menu, "BtnModListSlider" ) )
	ValidateScrollOffset()
}

void function OnDownArrowSelected( var button )
{
	file.scrollOffset += 1
	ValidateScrollOffset()
}

void function OnUpArrowSelected( var button )
{
	file.scrollOffset -= 1
	ValidateScrollOffset()
}

void function ValidateScrollOffset()
{
	if ( file.scrollOffset + PANELS_LEN > file.shown.len() )
		file.scrollOffset = file.shown.len() - PANELS_LEN
	if ( file.scrollOffset < 0 )
		file.scrollOffset = 0

	DisplayPanels()
	UpdateListSliderHeight()
	UpdateListSliderPosition()
}
