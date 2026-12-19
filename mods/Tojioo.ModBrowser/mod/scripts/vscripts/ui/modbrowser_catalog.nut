global function ModBrowser_LoadCatalog
global function ModBrowser_GetCatalog
global function ModBrowser_CompareVersions

global struct ModBrowserPackage
{
	string fullName
	string owner
	string name
	string version
	string description
	int downloads
	string dateUpdated
	array<string> categories
	array<string> dependencies
	string pageUrl
	bool isDeprecated
	bool isNsfw
}

const string PACKAGE_LIST_URL = "https://northstar.thunderstore.io/api/v1/package/"

struct
{
	array<ModBrowserPackage> packages
	bool loaded = false
} file

void function ModBrowser_LoadCatalog( void functionref( string ) onDone )
{
	if ( file.loaded )
	{
		onDone( "" )
		return
	}

	NSHttpGet(
		PACKAGE_LIST_URL,
		{},
		void function( HttpRequestResponse response ) : ( onDone )
		{
			onDone( ParseCatalog( response ) )
		},
		void function( HttpRequestFailure failure ) : ( onDone )
		{
			onDone( "Could not reach Thunderstore: " + failure.errorMessage )
		}
	)
}

array<ModBrowserPackage> function ModBrowser_GetCatalog()
{
	return file.packages
}

int function ModBrowser_CompareVersions( string a, string b )
{
	array<string> partsA = split( a, "." )
	array<string> partsB = split( b, "." )
	int count = partsA.len() > partsB.len() ? partsA.len() : partsB.len()

	for ( int i = 0; i < count; i++ )
	{
		int numberA = i < partsA.len() ? int( partsA[ i ] ) : 0
		int numberB = i < partsB.len() ? int( partsB[ i ] ) : 0
		if ( numberA != numberB )
			return numberA - numberB
	}

	return 0
}

string function ParseCatalog( HttpRequestResponse response )
{
	if ( !NSIsSuccessHttpCode( response.statusCode ) )
		return "Thunderstore answered HTTP " + response.statusCode

	// Thunderstore returns a top-level array, the decoder only accepts objects
	table wrapped = DecodeJSON( "{\"packages\":" + response.body + "}" )
	if ( !( "packages" in wrapped ) )
		return "Could not read the Thunderstore list"

	file.packages.clear()
	int skipped = 0
	string firstError = ""
	foreach ( var entry in expect array( wrapped[ "packages" ] ) )
	{
		// A malformed entry is skipped, because a script error would break the whole UI VM
		try
		{
			ModBrowserPackage ornull package = ParsePackage( expect table( entry ) )
			if ( package != null )
				file.packages.append( expect ModBrowserPackage( package ) )
		}
		catch ( ex )
		{
			if ( skipped == 0 )
				firstError = "" + ex

			skipped++
		}
	}

	if ( skipped > 0 )
		printt( "[ModBrowser] skipped " + skipped + " unreadable packages, first error: " + firstError )

	file.loaded = true
	return ""
}

ModBrowserPackage ornull function ParsePackage( table entry )
{
	array versions = expect array( entry[ "versions" ] )
	if ( versions.len() == 0 )
		return null

	// The plugin refuses these, so the browser doesn't offer them
	string fullName = expect string( entry[ "full_name" ] )
	if (
		fullName == "northstar-Northstar" || fullName == "northstar-NorthstarReleaseCandidate" || fullName == "ebkr-r2modman" ||
		fullName == "Kesomannen-GaleModManager"
	)
		return null

	table latest = expect table( versions[ 0 ] )
	string dateUpdated = expect string( entry[ "date_updated" ] )

	ModBrowserPackage package
	package.fullName = fullName
	package.owner = expect string( entry[ "owner" ] )
	package.name = expect string( entry[ "name" ] )
	package.version = expect string( latest[ "version_number" ] )
	package.description = expect string( latest[ "description" ] )
	package.dateUpdated = dateUpdated.slice( 0, 10 )
	package.pageUrl = expect string( entry[ "package_url" ] )
	package.isDeprecated = expect bool( entry[ "is_deprecated" ] )
	package.isNsfw = expect bool( entry[ "has_nsfw_content" ] )

	foreach ( var version in versions )
	{
		table versionEntry = expect table( version )
		package.downloads += expect int( versionEntry[ "downloads" ] )
	}

	foreach ( var category in expect array( entry[ "categories" ] ) )
		package.categories.append( expect string( category ) )

	foreach ( var dependency in expect array( latest[ "dependencies" ] ) )
	{
		string name = expect string( dependency )
		if ( name.find( "northstar-Northstar-" ) != 0 )
			package.dependencies.append( name )
	}

	return package
}
