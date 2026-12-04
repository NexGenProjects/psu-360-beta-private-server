PSU DNS
=======
Answers an Xbox 360's name lookups so Xbox Live's and Sega's server names lead to this PC (dns.ini: answer_ip, 10.0.0.116 to start with).
Every other name is looked up on the internet as usual.

1. Start DNS.exe on the PC whose address is answer_ip (the one running the PSU private server). Allow it through Windows Firewall when asked
   (private networks). It must be the only program using port 53 on that PC.
2. On the Xbox 360: Settings > System > Network Settings > (your network) > Configure Network > DNS Settings > Manual,
   Primary DNS = this PC's address (10.0.0.116).
3. Every lookup, and whatever the console sends to this PC afterwards on the watched ports, is written to dns.log next to DNS.exe.
   Send that file back so the next step can be built from what the console really asks for.
