PSU DNS
=======
Makes an Xbox 360 on your home network reach only this PC. Its Xbox Live and Sega server names point to this PC (dns.ini: answer_ip,
10.0.0.116 to start with); every other name is looked up on the internet as usual, unless you seal the console to this PC (step 3).

1. SET THIS PC'S ADDRESS
   dns.ini answer_ip and emulator_ip must match your network: answer_ip = this PC's address, emulator_ip = the Xbox's address
   (the Xbox shows both under Settings > System > Network Settings > your network). Nothing else on this PC may use port 53.

2. RUN IT
   Right-click DNS.exe > Run as administrator (administrator is needed only for the "capture" setting, which watches all the console's
   traffic). Allow it through Windows Firewall for private networks when asked.

3. POINT THE XBOX AT THIS PC
   On the Xbox: Settings > System > Network Settings > your network > Configure Network > IP Settings = Manual, keep its IP address and
   subnet mask, then:
     - DNS Settings = Manual, Primary DNS = this PC's address (10.0.0.116). This alone sends the lookups here.
     - To FORCE every bit of the console's traffic through this PC (so it can reach nothing but this PC): on the same IP Settings screen
       set Gateway = this PC's address. With this PC not sharing its internet, the console can then reach only the services this PC runs.
       (It will not reach the real internet; that is the point.)

4. READ THE LOG
   Every lookup, and every packet the console sends once its gateway points here, is written to dns.log next to DNS.exe. Send that file
   back and the next step can be built from exactly what the console asks for.

NOTE ON A STOCK (UN-MODDED) XBOX 360
   A normal console checks its Xbox Live sign-in with Microsoft's keys and installs only Microsoft-signed title updates. A home server
   cannot forge either, so pointing the console here lets us SEE and capture everything it sends, but the retail game's own sign-in will
   still refuse a home server. Running the game from a modded console (RGH/JTAG) or the emulator is what lets the server address be changed.
