/* Quiet background music (added 2026-12-26).
   TO CHANGE THE SONG: edit the page MediaWiki:Music (not this one): its line "song = " takes the name of an .ogg file uploaded to this wiki, its line "volume = " a number from 0 to 100.
   TO TURN THE MUSIC OFF OR ON for everybody: the same page, its line "music = " takes off or on (added 2026-12-27). Off: no sound, no button, and links load the usual way.
   Without a song the tune below plays: our own, a list of notes that the browser plays itself.
   It starts by itself as soon as the browser allows sound (most wait for the first click or key), loops, and a button in the corner turns it off for good. */
( function () {
	'use strict';
	var BEAT = 60 / 66, KEY = 'psuMusic', AC = window.AudioContext || window.webkitAudioContext;
	if ( !AC || /[?&](action=(edit|submit)|veaction=)/.test( location.search ) ) { return; }
	// chords, one a bar, 8 bars: the left hand breaks them, a faint pad holds them; numbers are MIDI notes
	var CHORDS = [ [ 38, 57, 60, 64, 65 ], [ 34, 53, 57, 60, 65 ], [ 41, 55, 57, 60, 64 ], [ 36, 55, 59, 62, 64 ], [ 38, 57, 60, 64, 69 ], [ 31, 53, 58, 62, 65 ], [ 34, 53, 57, 62, 65 ], [ 33, 52, 55, 59, 64 ] ];
	// the right hand: [ beat, note ]
	var MELODY = [ [ 0, 81 ], [ 1.5, 76 ], [ 3, 77 ], [ 5, 72 ], [ 6.5, 74 ], [ 8, 79 ], [ 9.5, 76 ], [ 11, 72 ], [ 13, 74 ], [ 14.5, 71 ], [ 16, 76 ], [ 17.5, 81 ], [ 19, 84 ], [ 21, 82 ], [ 22.5, 77 ], [ 24, 81 ], [ 25.5, 77 ], [ 27, 74 ], [ 29, 76 ], [ 30.5, 71 ] ];
	var BEATS = 32, LOOP = BEATS * BEAT;

	function hz( n ) { return 440 * Math.pow( 2, ( n - 69 ) / 12 ); }

	function voice( ctx, out, type, f, at, len, gain, rise, fall ) {
		var o = ctx.createOscillator(), g = ctx.createGain();
		o.type = type; o.frequency.value = f;
		g.gain.setValueAtTime( 0.0001, at );
		g.gain.linearRampToValueAtTime( gain, at + rise );
		g.gain.setValueAtTime( gain, Math.max( at + rise, at + len - fall ) );
		g.gain.exponentialRampToValueAtTime( 0.0001, at + len );
		o.connect( g ); g.connect( out ); o.start( at ); o.stop( at + len + 0.05 );
	}

	// a soft piano: a string's overtones, a quick touch, the brightness going before the tone does
	function piano( ctx, out, n, at, gain, len ) {
		var o = ctx.createOscillator(), f = ctx.createBiquadFilter(), g = ctx.createGain(), bright = Math.min( 5200, hz( n ) * 6 + 700 );
		ctx.psuWave = ctx.psuWave || ctx.createPeriodicWave( new Float32Array( [ 0, 0, 0, 0, 0, 0, 0, 0, 0 ] ), new Float32Array( [ 0, 1, 0.46, 0.24, 0.17, 0.09, 0.07, 0.03, 0.02 ] ) );
		o.setPeriodicWave( ctx.psuWave ); o.frequency.value = hz( n );
		f.type = 'lowpass'; f.frequency.setValueAtTime( bright, at ); f.frequency.exponentialRampToValueAtTime( Math.max( 300, hz( n ) * 1.6 ), at + len * 0.7 );
		g.gain.setValueAtTime( 0.0001, at ); g.gain.linearRampToValueAtTime( gain, at + 0.008 );
		g.gain.exponentialRampToValueAtTime( gain * 0.42, at + 0.35 ); g.gain.exponentialRampToValueAtTime( 0.0001, at + len );
		o.connect( f ); f.connect( g ); g.connect( out ); o.start( at ); o.stop( at + len + 0.05 );
	}

	// a note still to come is played; one from less than a second and a half ago rings on, softer
	function strike( ctx, out, n, at, gain, len, from ) {
		if ( at >= from ) { piano( ctx, out, n, at, gain, len ); } else if ( from - at < 1.5 ) { piano( ctx, out, n, from, gain * 0.35, len - ( from - at ) ); }
	}

	// one round of the tune, from time t0
	function round( ctx, soft, wet, t0, from ) {
		CHORDS.forEach( function ( c, i ) {
			var bar = t0 + i * 4 * BEAT;
			var end = bar + 4.6 * BEAT, on = Math.max( bar, from );
			if ( end - on > 1.8 ) {
				c.forEach( function ( n, k ) { voice( ctx, soft, 'sine', hz( n ), on, end - on, k ? 0.022 : 0.07, on > bar ? 0.15 : 1.1, 1.5 ); } );
			}
			[ [ 0, c[ 0 ] + 12, 0.2 ], [ 1, c[ 1 ], 0.12 ], [ 1.5, c[ 2 ], 0.11 ], [ 2, c[ 3 ], 0.12 ], [ 2.5, c[ 2 ], 0.1 ], [ 3, c[ 1 ], 0.11 ] ].forEach( function ( p ) {
				var at = bar + p[ 0 ] * BEAT;
				strike( ctx, wet, p[ 1 ], at, p[ 2 ], 3.2, from );
			} );
		} );
		MELODY.forEach( function ( m, i ) {
			var at = t0 + m[ 0 ] * BEAT + 0.012 * ( i % 3 );
			strike( ctx, wet, m[ 1 ], at, i % 2 ? 0.2 : 0.24, 3.6, from );
		} );
	}

	function build( ctx ) {
		var master = ctx.createGain(), low = ctx.createBiquadFilter(), wet = ctx.createGain(), delay = ctx.createDelay( 2 ), back = ctx.createGain(), send = ctx.createGain();
		low.type = 'lowpass'; low.frequency.value = 1400;
		delay.delayTime.value = 0.75 * BEAT; back.gain.value = 0.32; send.gain.value = 0.28;
		low.connect( master ); wet.connect( master ); wet.connect( send ); send.connect( delay ); delay.connect( back ); back.connect( delay ); delay.connect( master );
		return { master: master, soft: low, wet: wet };
	}
	window.psuMusicTest = function ( seconds ) {      // for checking the level: the whole tune worked out at once, without sound
		var O = window.OfflineAudioContext || window.webkitOfflineAudioContext, ctx = new O( 1, 44100 * seconds, 44100 ), b = build( ctx );
		b.master.gain.value = 1; b.master.connect( ctx.destination );
		for ( var t = 0; t < seconds; t += LOOP ) { round( ctx, b.soft, b.wet, t, 0 ); }
		return ctx.startRendering();
	};

	var ctx, b, next, timer, button, begun = null, carried = false;
	// where the tune was, kept in the browser: the next page goes on as if it had never stopped, a later visit where it was left
	function place() { try { var p = JSON.parse( localStorage.getItem( KEY + 'At' ) || 'null' ); if ( p && p.song ) { p = null; } var gone = p ? ( Date.now() - p.at ) / 1000 : 1e9; carried = gone < 15; return !p ? 0 : ( p.t + ( carried ? gone : 0 ) ) % LOOP; } catch ( e ) { return 0; } }
	function keep() {
		if ( tune && !tune.paused ) { try { localStorage.setItem( KEY + 'At', JSON.stringify( { t: tune.currentTime, at: Date.now(), song: set.song } ) ); } catch ( e ) {} return; }
		if ( begun !== null && ctx.state === 'running' ) { try { localStorage.setItem( KEY + 'At', JSON.stringify( { t: ctx.currentTime - begun, at: Date.now() } ) ); } catch ( e ) {} }
	}
	// ---- the settings page MediaWiki:Music: read once, remembered, looked at again in the background
	var SET = KEY + 'Set', set = { music: false, song: '', volume: 5 }, tune = null, broken = false, songTimer = null;
	function read( text ) {
		var o = { music: true, song: '', volume: 5 };
		String( text || '' ).split( /\n/ ).forEach( function ( l ) {
			var m = l.match( /^\s*(music|song|volume)\s*=\s*(.*?)\s*$/i );
			if ( m && m[ 1 ].toLowerCase() === 'song' ) { o.song = m[ 2 ].replace( /^\[*:?\s*(?:File|Media)\s*:\s*/i, '' ).replace( /\]+$/, '' ).trim(); }
			if ( m && m[ 1 ].toLowerCase() === 'music' ) { o.music = !/^(off|no|0)$/i.test( m[ 2 ] ); }
			if ( m && m[ 1 ].toLowerCase() === 'volume' && m[ 2 ] !== '' && isFinite( parseFloat( m[ 2 ] ) ) ) { o.volume = Math.max( 0, Math.min( 100, parseFloat( m[ 2 ] ) ) ); }
		} );
		return o;
	}
	function settings( then ) {
		var had = null;
		try { had = JSON.parse( localStorage.getItem( SET ) || 'null' ); } catch ( e ) {}
		if ( had && had.music !== true ) { had = null; }      // off, or remembered before there was a switch: silent until the page is read
		if ( had ) { set = had; then(); }
		$.ajax( { url: mw.util.getUrl( 'MediaWiki:Music', { action: 'raw', ctype: 'text/plain' } ), dataType: 'text', cache: true } ).then( function ( t ) { return read( t ); }, function () { return $.Deferred().resolve( had || read( 'music = off' ) ); } ).then( function ( now ) {
			var other = !had || now.song !== set.song || now.volume !== set.volume;
			set = now; try { localStorage.setItem( SET, JSON.stringify( now ) ); } catch ( e ) {}
			if ( !now.music ) { quiet(); } else if ( !had ) { then(); } else if ( other ) { swap(); }
		} );
	}
	function quiet() {      // the wiki's music is off
		window.psuMusicOn = false; heard();
		if ( tune ) { tune.pause(); tune = null; }
		if ( ctx ) { ctx.suspend(); }
		if ( button ) { button.remove(); button = null; }
	}
	function loud() { return set.volume / 100; }
	// ---- a song from a file
	function songUrl( n ) { return mw.util.getUrl( 'Special:Redirect/file/' + n ); }
	function songStart() {
		var p, me;
		if ( !tune ) {
			tune = me = new Audio(); tune.loop = true; tune.preload = 'auto'; tune.src = songUrl( set.song );
			try { p = JSON.parse( localStorage.getItem( KEY + 'At' ) || 'null' ); } catch ( e ) {}
			var was = p && p.song === set.song ? p : null, near = was && Date.now() - was.at < 15000;
			tune.addEventListener( 'loadedmetadata', function () { if ( was && isFinite( me.duration ) ) { me.currentTime = ( was.t + ( near ? ( Date.now() - was.at ) / 1000 : 0 ) ) % me.duration; } } );
			tune.addEventListener( 'error', function () { if ( tune !== me ) { return; } broken = true;      // an old song's late error does not count
				 tune = null; if ( window.console ) { console.warn( 'Music: the file "' + set.song + '" cannot be played, the tune of the wiki plays instead. It must be an .ogg file uploaded to this wiki.' ); } start(); } );
			clearInterval( songTimer ); songTimer = setInterval( keep, 1000 );
		}
		tune.volume = loud();
		p = tune.play();
		if ( p && p.then ) { p.then( heard, function () {} ); }
	}
	function heard() { document.removeEventListener( 'pointerdown', start ); document.removeEventListener( 'keydown', start ); }
	function swap() {      // the settings changed while a page was open
		broken = false;
		if ( tune ) { tune.pause(); tune = null; }
		if ( ctx ) { b.master.gain.cancelScheduledValues( ctx.currentTime ); b.master.gain.setTargetAtTime( set.song ? 0 : loud(), ctx.currentTime, 0.3 ); }
		start();
	}
	function saved() { try { return localStorage.getItem( KEY ); } catch ( e ) { return null; } }
	function save( v ) { try { localStorage.setItem( KEY, v ); } catch ( e ) {} }
	function playing() { return tune ? !tune.paused : !!( ctx && ctx.state === 'running' && !document.hidden ); }
	function show() {
		var off = saved() === 'off';
		button.textContent = off ? '♪ Music off' : '♪ Music';
		button.setAttribute( 'aria-pressed', off ? 'false' : 'true' );
		button.style.opacity = off ? '0.55' : '0.9';
	}
	function ahead() { while ( next < ctx.currentTime + 4 ) { round( ctx, b.soft, b.wet, next, ctx.currentTime ); next += LOOP; } }
	function start() {
		if ( !set.music || saved() === 'off' ) { return; }
		if ( set.song && !broken ) { songStart(); return; }
		if ( !ctx ) {
			ctx = new AC(); b = build( ctx ); b.master.gain.value = 0; b.master.connect( ctx.destination );
		}
		ctx.resume().then( function () {
			if ( ctx.state !== 'running' || saved() === 'off' ) { return; }
			if ( begun === null ) { begun = ctx.currentTime + 0.03 - place(); next = begun; ahead(); timer = setInterval( function () { ahead(); keep(); }, 1000 ); }
			b.master.gain.cancelScheduledValues( ctx.currentTime ); b.master.gain.setTargetAtTime( loud(), ctx.currentTime, carried ? 0.12 : 1.2 );
			heard();
		}, function () {} );
	}
	function begin() {
		window.psuMusicOn = true;
		button = document.createElement( 'button' );
		button.type = 'button'; button.id = 'psu-music'; button.title = 'Quiet background music. Click to turn it on or off; the wiki remembers it.';
		button.addEventListener( 'pointerdown', function ( e ) { e.stopPropagation(); } );
		button.addEventListener( 'click', function () {
			if ( saved() === 'off' || !playing() ) { save( 'on' ); start(); } else { save( 'off' ); if ( tune ) { tune.pause(); } if ( ctx ) { b.master.gain.setTargetAtTime( 0, ctx.currentTime, 0.1 ); setTimeout( function () { if ( saved() === 'off' ) { ctx.suspend(); } }, 600 ); } }
			show();
		} );
		document.body.appendChild( button ); show();
		document.addEventListener( 'pointerdown', start ); document.addEventListener( 'keydown', start );
		document.addEventListener( 'visibilitychange', function () { if ( tune ) { if ( document.hidden ) { keep(); tune.pause(); } else if ( saved() !== 'off' ) { start(); } } else if ( ctx ) { if ( document.hidden ) { ctx.suspend(); } else if ( set.music && saved() !== 'off' ) { ctx.resume(); } } } );
		window.addEventListener( 'pagehide', keep );
		start();
	}
	$( function () { mw.loader.using( 'mediawiki.util' ).then( function () { settings( begin ); } ); } );
	window.psuMusicPlaying = playing;
}() );

/* The music plays on from page to page (added 2026-12-26): a click on a normal link between two articles swaps the article only, so nothing around it stops. With the music off (MediaWiki:Music) every link loads the usual way.
   Edit, talk, file, user and special pages, and anything that goes wrong here, load the usual way. */
( function () {
	'use strict';
	var html = document.documentElement, ids = mw.config.get( 'wgNamespaceIds' ), here = null, turn = 0, WAIT = 8000;
	function article() { return mw.config.get( 'wgAction' ) === 'view' && mw.config.get( 'wgNamespaceNumber' ) === 0 && !/[?&]/.test( location.search ) && !html.classList.contains( 've-active' ); }
	function target( a ) {      // the address of an article this can show, or null
		var u, name, ns;
		if ( !a || !a.getAttribute( 'href' ) || a.target || a.hasAttribute( 'download' ) || a.getAttribute( 'role' ) === 'button' ) { return null; }
		try { u = new URL( a.href, location.href ); name = decodeURIComponent( u.pathname ); } catch ( e ) { return null; }
		if ( u.origin !== location.origin || u.search || name.indexOf( '/wiki/' ) !== 0 || name.length < 7 ) { return null; }
		ns = name.slice( 6 ).split( ':' );
		if ( ns.length > 1 && ids[ ns[ 0 ].toLowerCase().replace( / /g, '_' ) ] !== undefined ) { return null; }
		return u;
	}
	function show( u ) { html.classList.remove( 'psu-loading' ); location.href = u.href; }
	function styles( doc ) {      // a page may need a style sheet this one has not: put before the wiki's own, and waited for
		var last = document.querySelector( 'link[rel="stylesheet"][href*="modules=site.styles"]' ), waits = [];
		doc.querySelectorAll( 'head link[rel="stylesheet"]' ).forEach( function ( l ) {
			var h = l.getAttribute( 'href' ), n;
			if ( Array.prototype.some.call( document.querySelectorAll( 'link[rel="stylesheet"]' ), function ( x ) { return x.getAttribute( 'href' ) === h; } ) ) { return; }
			n = document.createElement( 'link' ); n.rel = 'stylesheet'; n.href = h;
			waits.push( new Promise( function ( ok ) { n.onload = n.onerror = ok; setTimeout( ok, 2000 ); } ) );
			if ( last ) { last.parentNode.insertBefore( n, last ); } else { document.head.appendChild( n ); }
		} );
		return Promise.all( waits );
	}
	function put( doc, conf, u, back ) {
		var oldMain = document.getElementById( 'content' ), main = doc.getElementById( 'content' ), toc = doc.getElementById( 'vector-toc' ), app = document.getElementById( 'vector-appearance' ), open, box, foot, side, pinned, place;
		open = app && oldMain.contains( app ) ? app.parentNode.id : null;      // the Appearance menu can be pinned beside the article: it moves along
		// the column beside the article holds its table of contents, on pages that have one
		var COLUMN = '.vector-column-start', BOX = COLUMN + ' > .vector-sticky-pinned-container', was = document.querySelector( BOX ), now = doc.querySelector( BOX ), column = document.querySelector( COLUMN );
		if ( was ) { was.remove(); }
		if ( now && column ) { column.appendChild( document.importNode( now, true ) ); }
		else if ( now ) { document.querySelector( '.mw-content-container' ).before( document.importNode( doc.querySelector( COLUMN ), true ) ); }      // a page without one has no column at all
		main = document.importNode( main, true );
		main.querySelectorAll( 'script' ).forEach( function ( s ) { s.remove(); } );
		oldMain.replaceWith( main );
		if ( open && document.getElementById( open ) ) { document.getElementById( open ).appendChild( app ); }
		// the table of contents: beside the article, or in the menu at the title, as the reader has it
		html.classList.toggle( 'vector-toc-available', !!toc );
		side = document.getElementById( 'vector-toc' ); box = document.getElementById( 'vector-page-titlebar-toc-unpinned-container' ); place = document.getElementById( 'vector-toc-pinned-container' );
		pinned = html.classList.contains( 'vector-feature-toc-pinned-clientpref-1' ) && window.matchMedia( '(min-width: 1120px)' ).matches;
		if ( side && box && place ) { ( pinned ? place : box ).appendChild( side ); }
		foot = document.getElementById( 'footer-info-lastmod' ); if ( foot && doc.getElementById( 'footer-info-lastmod' ) ) { foot.textContent = doc.getElementById( 'footer-info-lastmod' ).textContent; }
		document.title = doc.title;
		Array.prototype.slice.call( document.body.classList ).forEach( function ( c ) { if ( /^(root)?page-/.test( c ) ) { document.body.classList.remove( c ); } } );
		Array.prototype.slice.call( doc.body.classList ).forEach( function ( c ) { if ( /^(root)?page-/.test( c ) ) { document.body.classList.add( c ); } } );
		html.classList.remove( 'vector-below-page-title', 'psu-loading' ); document.body.classList.remove( 'vector-sticky-header-visible' );
		html.classList.add( 'psu-swapped' );      // the bar that comes down while scrolling still belongs to the first page: its edit links would lead there (Common.css hides it)
		document.querySelectorAll( '.vector-header .vector-dropdown-checkbox:checked, #main-menu-input:checked' ).forEach( function ( c ) { c.checked = false; } );
		mw.config.set( conf );
		here = u.pathname;
		if ( !back ) { history.pushState( { psu: 1, y: 0 }, '', u.href ); }
		mw.hook( 'wikipage.content' ).fire( $( '#mw-content-text' ) );
	}
	function scroll( u, y ) {
		var t = null, h;
		if ( y === undefined && u.hash.length > 1 ) { try { t = document.getElementById( decodeURIComponent( u.hash.slice( 1 ) ) ); } catch ( e ) {} }
		if ( t ) { t.scrollIntoView(); } else { window.scrollTo( 0, y || 0 ); }
		h = document.getElementById( 'firstHeading' );
		if ( h ) { h.setAttribute( 'tabindex', '-1' ); h.style.outline = 'none'; h.focus( { preventScroll: true } ); }      // a screen reader goes on at the new page's title
	}
	function load( u, y ) {
		var mine = ++turn, late = setTimeout( function () { if ( mine === turn ) { turn++; show( u ); } }, WAIT );
		html.classList.add( 'psu-loading' );
		fetch( u.pathname, { credentials: 'same-origin' } ).then( function ( r ) {
			if ( !r.ok || !/text\/html/.test( r.headers.get( 'content-type' ) || '' ) ) { throw new Error( 'answer ' + r.status ); }
			return r.text();
		} ).then( function ( text ) {
			var doc = new DOMParser().parseFromString( text, 'text/html' ), m = text.match( /RLCONF\s*=\s*(\{[\s\S]*?\});\s*RLSTATE/ ), p = text.match( /RLPAGEMODULES\s*=\s*(\[[\s\S]*?\]);/ ), conf;
			if ( !m || !doc.getElementById( 'content' ) || !doc.getElementById( 'mw-content-text' ) ) { throw new Error( 'not an article' ); }
			conf = new Function( 'return ' + m[ 1 ] )();
			if ( conf.wgAction !== 'view' || conf.wgNamespaceNumber !== 0 || conf.skin !== undefined && conf.skin !== mw.config.get( 'skin' ) ) { throw new Error( 'not an article' ); }
			return styles( doc ).then( function () {
				if ( mine !== turn ) { return; }
				clearTimeout( late );
				put( doc, conf, u, y !== undefined );
				scroll( u, y );
				if ( p ) { mw.loader.load( JSON.parse( p[ 1 ] ).filter( function ( n ) { return mw.loader.getState( n ) === 'registered'; } ) ); }
			} );
		} ).catch( function ( e ) { clearTimeout( late ); if ( mine === turn ) { if ( window.console ) { console.log( 'page by the usual way: ' + e.message ); } show( u ); } } );
	}
	document.addEventListener( 'click', function ( e ) {
		var a = e.target.closest ? e.target.closest( 'a' ) : null, u;
		if ( html.classList.contains( 'psu-swapped' ) && a && a.href && /[?&](action|veaction)=|#\/editor/.test( a.href ) && document.getElementById( 'content' ).contains( a ) ) {
			// editing starts on a freshly loaded page, so that it is always the page one sees
			if ( e.button === 0 && !e.ctrlKey && !e.metaKey && !e.shiftKey && !e.altKey && !/#\/editor/.test( a.href ) ) { e.preventDefault(); e.stopImmediatePropagation(); location.href = a.href; }
			else if ( /#\/editor/.test( a.href ) ) { e.preventDefault(); e.stopImmediatePropagation(); location.href = mw.util.getUrl( null, { action: 'edit' } ); }
		}
	}, true );
	document.addEventListener( 'click', function ( e ) {
		var a, u, li;
		document.querySelectorAll( '.psu-swapped #content .vector-dropdown-checkbox:checked' ).forEach( function ( c ) { if ( !c.parentNode.contains( e.target ) ) { c.checked = false; } } );
		if ( e.defaultPrevented || !e.target.closest ) { return; }
		li = html.classList.contains( 'psu-swapped' ) && e.target.closest( '.vector-toc-toggle' );
		if ( li ) { li = li.closest( '.vector-toc-list-item' ); if ( li ) { li.classList.toggle( 'vector-toc-list-item-expanded' ); } return; }
		if ( e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey ) { return; }
		a = e.target.closest( 'a' ); u = target( a );
		if ( !window.psuMusicOn || !u || !article() || u.pathname === location.pathname ) { return; }      // a jump within the page is the browser's own
		e.preventDefault();
		if ( here === null ) { here = location.pathname; }
		history.scrollRestoration = 'manual';
		history.replaceState( { psu: 1, y: window.scrollY }, '' );
		load( u );
	} );
	window.addEventListener( 'popstate', function ( e ) {
		if ( here === null || location.pathname === here && !/[?&]/.test( location.search ) ) { return; }      // a jump within the page, or the picture viewer
		var u = new URL( location.href );
		if ( u.search || !e.state || !e.state.psu ) { location.reload(); return; }
		load( u, e.state.y || 0 );
	} );
	window.addEventListener( 'pagehide', function () { if ( here !== null ) { history.scrollRestoration = 'auto'; } } );
}() );