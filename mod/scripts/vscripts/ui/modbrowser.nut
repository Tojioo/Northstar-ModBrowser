global function ModBrowser_Init
global function ModBrowser_Search
global function ModBrowser_Install

const string PACKAGE_LIST_URL = "https://northstar.thunderstore.io/api/v1/package/"
const string QUEUE_FILE = "install-queue.json"
const string RESULT_FILE = "install-result.json"
const int MAX_RESULTS = 10
const int RESULT_TIMEOUT_SECONDS = 60

void function ModBrowser_Init()
{
	printt( "[ModBrowser] loaded. Commands: mb_search <text>, mb_install <Owner-Name>" )
}

void function ModBrowser_Search( array<string> args )
{
	if ( args.len() == 0 )
	{
		printt( "[ModBrowser] usage: mb_search <text>" )
		return
	}

	string term = args[0].tolower()
	printt( "[ModBrowser] fetching package list..." )
	NSHttpGet( PACKAGE_LIST_URL, {},
		void function( HttpRequestResponse response ) : ( term )
		{
			PrintMatches( response, term )
		},
		void function( HttpRequestFailure failure )
		{
			printt( "[ModBrowser] request failed: " + failure.errorMessage )
		} )
}

void function PrintMatches( HttpRequestResponse response, string term )
{
	if ( !NSIsSuccessHttpCode( response.statusCode ) )
	{
		printt( "[ModBrowser] HTTP " + response.statusCode )
		return
	}

	// Thunderstore returns a top-level array, the decoder only accepts objects
	table wrapped = DecodeJSON( "{\"packages\":" + response.body + "}" )
	if ( !( "packages" in wrapped ) )
	{
		printt( "[ModBrowser] could not parse package list" )
		return
	}

	array packages = expect array( wrapped["packages"] )
	printt( "[ModBrowser] " + packages.len() + " packages, " + ( response.body.len() / 1024 ) + " KB" )

	int shown = 0
	foreach ( var entry in packages )
	{
		table package = expect table( entry )
		string fullName = expect string( package["full_name"] )
		if ( fullName.tolower().find( term ) == null )
			continue

		array versions = expect array( package["versions"] )
		table latest = expect table( versions[0] )
		printt( "  " + fullName + "  " + expect string( latest["version_number"] ) )

		shown++
		if ( shown >= MAX_RESULTS )
			break
	}

	if ( shown == 0 )
		printt( "[ModBrowser] no match for '" + term + "'" )
}

void function ModBrowser_Install( array<string> args )
{
	if ( args.len() != 1 )
	{
		printt( "[ModBrowser] usage: mb_install <Owner-Name>" )
		return
	}

	// Remove an old answer first, otherwise it would be read as the answer to this request
	if ( NSDoesFileExist( RESULT_FILE ) )
		NSDeleteFile( RESULT_FILE )

	NSSaveFile( QUEUE_FILE, EncodeJSON( { package = args[0] } ) )
	printt( "[ModBrowser] requested " + args[0] + ", waiting for receiver..." )
	thread WaitForResult()
}

void function WaitForResult()
{
	for ( int i = 0; i < RESULT_TIMEOUT_SECONDS; i++ )
	{
		wait 1
		if ( NSDoesFileExist( RESULT_FILE ) )
		{
			NSLoadFile( RESULT_FILE, PrintResult )
			return
		}
	}

	printt( "[ModBrowser] no answer after " + RESULT_TIMEOUT_SECONDS + " s. Is the receiver running?" )
}

void function PrintResult( string data )
{
	printt( "[ModBrowser] receiver: " + data )
	NSDeleteFile( RESULT_FILE )
}