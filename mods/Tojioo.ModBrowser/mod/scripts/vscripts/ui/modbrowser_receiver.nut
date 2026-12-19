global function ModBrowser_SendRequest
global function ModBrowser_IsRequestRunning

global struct ModBrowserResponse
{
	bool answered = false
	string status
	string message
	table<string, string> installed
	string version
}

const string REQUEST_FILE = "request.json"
const string RESPONSE_FILE = "response.json"

// The answer is kept in plain fields, because a struct field can only hold a reference and the parsed struct is local
struct
{
	int counter = 0
	bool running = false
	string expectedId = ""
	bool matched = false
	bool loading = false
	string answerStatus = ""
	string answerMessage = ""
	table<string, string> answerInstalled
	string answerVersion = ""
} file

bool function ModBrowser_SendRequest( string requestType, string package, int timeoutSeconds, void functionref( ModBrowserResponse ) onDone )
{
	if ( file.running )
		return false

	file.running = true
	file.matched = false
	file.counter++

	// The random part keeps ids unique across game restarts, and the id alone tells an old answer from this one
	file.expectedId = format( "%i-%i", RandomInt( 1000000000 ), file.counter )

	NSSaveFile( REQUEST_FILE, EncodeJSON( { id = file.expectedId, type = requestType, package = package } ) )
	thread WaitForResponse( timeoutSeconds, onDone )
	return true
}

bool function ModBrowser_IsRequestRunning()
{
	return file.running
}

void function WaitForResponse( int timeoutSeconds, void functionref( ModBrowserResponse ) onDone )
{
	for ( int i = 0; i < timeoutSeconds * 2 && !file.matched; i++ )
	{
		wait 0.5

		// One read at a time, Safe I/O runs every read on its own thread behind a shared lock
		if ( !file.loading && NSDoesFileExist( RESPONSE_FILE ) )
		{
			file.loading = true
			NSLoadFile( RESPONSE_FILE, ReadResponse, OnResponseLoadFailed )
		}
	}

	file.running = false

	ModBrowserResponse response
	response.answered = file.matched
	if ( file.matched )
	{
		response.status = file.answerStatus
		response.message = file.answerMessage
		response.installed = file.answerInstalled
		response.version = file.answerVersion
	}
	else
	{
		response.status = "timeout"
		response.message = "No answer from the ModBrowser plugin after " + timeoutSeconds + " s."
	}

	onDone( response )
}

void function OnResponseLoadFailed()
{
	file.loading = false
}

void function ReadResponse( string data )
{
	file.loading = false

	try
	{
		table parsed = DecodeJSON( data )

		// A late answer to an earlier request carries another id and is ignored
		if ( !( "id" in parsed ) || expect string( parsed[ "id" ] ) != file.expectedId )
			return

		table<string, string> installed = {}
		foreach ( var entry in expect array( parsed[ "installed" ] ) )
		{
			table item = expect table( entry )
			installed[ expect string( item[ "package" ] ) ] <- expect string( item[ "version" ] )
		}

		file.answerStatus = expect string( parsed[ "status" ] )
		file.answerMessage = expect string( parsed[ "message" ] )
		file.answerInstalled = installed

		// Receivers before 0.3.0 send no version, which the menu shows as a mismatch
		file.answerVersion = ( "version" in parsed ) ? expect string( parsed[ "version" ] ) : "unknown"
		file.matched = true
	}
	catch ( ex )
	{
		printt( "[ModBrowser] unreadable receiver response: " + ex )
	}
}
