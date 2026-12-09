global function ModBrowser_DebugInit

void function ModBrowser_DebugInit()
{
	thread DebugCatalogLater()
	thread DebugReceiverLater()
}

void function DebugReceiverLater()
{
	wait 5

	printt( "[ModBrowser] asking receiver for status..." )
	ModBrowser_SendRequest( "status", "", 2, PrintDebugResponse )
	while ( ModBrowser_IsRequestRunning() )
		wait 0.5

	printt( "[ModBrowser] asking receiver to install northstar-Northstar, expecting a rejection..." )
	ModBrowser_SendRequest( "install", "northstar-Northstar", 120, PrintDebugResponse )
}

void function PrintDebugResponse( ModBrowserResponse response )
{
	printt( format( "[ModBrowser] answered=%s status=%s installed=%i message=%s", response.answered ? "yes" : "no", response.status, response.installed.len(), response.message ) )
}

// Runs from a UI thread instead of a console command, which is how the menu will load the catalog
void function DebugCatalogLater()
{
	wait 5

	printt( "[ModBrowser] loading catalog..." )
	ModBrowser_LoadCatalog( void function( string error )
	{
		if ( error != "" )
		{
			printt( "[ModBrowser] catalog failed: " + error )
			return
		}

		array<ModBrowserPackage> packages = ModBrowser_GetCatalog()
		printt( "[ModBrowser] " + packages.len() + " packages" )
		for ( int i = 0; i < 3 && i < packages.len(); i++ )
		{
			ModBrowserPackage package = packages[ i ]
			printt( format( "  %s %s, %i downloads, updated %s, %i categories, %i dependencies", package.fullName, package.version, package.downloads, package.dateUpdated, package.categories.len(), package.dependencies.len() ) )
		}

		printt( "[ModBrowser] 1.10.0 vs 1.9.0: " + ModBrowser_CompareVersions( "1.10.0", "1.9.0" ) + ", 1.0 vs 1.0.0: " + ModBrowser_CompareVersions( "1.0", "1.0.0" ) )
	} )
}