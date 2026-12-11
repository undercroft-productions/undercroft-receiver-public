using System;
using System.Collections.Generic;
using System.Linq;

internal static class Catalog
{
	public const string All = "All banks";

	public const string FavoriteBank = "Favorites";

	public const string RecentBank = "Recent tuning";

	private static readonly Preset[] StarterFavorites = new Preset[16]
	{
		new Preset("WRMI · 19 m", 15770.0, "AM"),
		new Preset("WRMI · 31 m", 9395.0, "AM"),
		new Preset("WRMI · 49 m", 5950.0, "AM"),
		new Preset("WBCQ · The Planet", 7490.0, "AM"),
		new Preset("WABC New York", 770.0, "AM"),
		new Preset("WSB Atlanta candidate", 750.0, "AM"),
		new Preset("WWV / WWVH · 10 MHz", 10000.0, "AM"),
		new Preset("WWV / WWVH · 5 MHz", 5000.0, "AM"),
		new Preset("NMF Boston · 6340.5 fax", 6338.6, "USB"),
		new Preset("NMF Boston · 9110 fax", 9108.1, "USB"),
		new Preset("NMF Boston · 4235 fax", 4233.1, "USB"),
		new Preset("20 m analog SSTV", 14230.0, "USB"),
		new Preset("Pirate band · 6925 USB", 6925.0, "USB"),
		new Preset("Pirate band · 6950 USB", 6950.0, "USB"),
		new Preset("New York Radio · North Atlantic", 8933.0, "USB"),
		new Preset("The Buzzer", 4625.0, "USB")
	};

	public static readonly Memory[] Memories = new Memory[116]
	{
		new Memory("WRMI & North America", "WRMI · 31 m", 9395.0, "AM", "Eastern North America evening candidate."),
		new Memory("WRMI & North America", "WRMI · 19 m", 15770.0, "AM", "Joe’s regular East Coast test frequency."),
		new Memory("WRMI & North America", "WRMI · 49 m", 5950.0, "AM", "Try after dark; schedules vary."),
		new Memory("WRMI & North America", "WRMI · 31 m south beam", 9955.0, "AM", "This frequency is also carried on the station’s online stream."),
		new Memory("WRMI & North America", "WRMI · 49 m", 5850.0, "AM", "Check EiBi for actual scheduled broadcasts."),
		new Memory("WRMI & North America", "WRMI · 31 m", 9455.0, "AM", "Check EiBi for the scheduled program."),
		new Memory("WRMI & North America", "WRMI · 16 m", 17790.0, "AM", "Daytime candidate. Check the current schedule."),
		new Memory("WRMI & North America", "WBCQ · The Planet", 7490.0, "AM", "Maine. Program varies by time and day."),
		new Memory("WRMI & North America", "WBCQ · 31 m", 9330.0, "AM", "Check current schedule."),
		new Memory("WRMI & North America", "WRMI · 60 m", 5010.0, "AM", "Caribbean beam; check On Air for current programs."),
		new Memory("WRMI & North America", "WRMI · WRN / Legends", 5050.0, "AM", "Evening relay candidate; use On Air for the program."),
		new Memory("WRMI & North America", "WRMI · 49 m alternate", 5800.0, "AM", "Broadcast schedule varies by day and channel."),
		new Memory("WRMI & North America", "WRMI · 41 m northeast beam", 7730.0, "AM", "Eastern North America beam; try in the evening."),
		new Memory("WRMI & North America", "WRMI · 41 m", 7780.0, "AM", "Central America beam; compare a southern receiver."),
		new Memory("World Broadcast", "BBC World Service · 19 m", 15400.0, "AM", "Check EiBi. Try a European or African receiver."),
		new Memory("World Broadcast", "Radio Romania International · 31 m", 9620.0, "AM", "Language and beam vary; use EiBi."),
		new Memory("World Broadcast", "International broadcast check · 25 m", 11930.0, "AM", "Shared channel; compare the program with nearby frequencies and listen for a station ID."),
		new Memory("World Broadcast", "RNZ Pacific · 31 m", 9700.0, "AM", "Try a New Zealand or Australian receiver. There may also be DRM periods."),
		new Memory("World Broadcast", "RNZ Pacific · 25 m", 11725.0, "AM", "Check time on EiBi; test an Oceania receiver."),
		new Memory("World Broadcast", "RNZ Pacific · 19 m", 15720.0, "AM", "Check time on EiBi; test an Oceania receiver."),
		new Memory("World Broadcast", "Rádio Nacional da Amazônia", 11780.0, "AM", "Portuguese; try a receiver in South America if weak."),
		new Memory("World Broadcast", "Shortwave broadcast check · 19 m", 15520.0, "AM", "Look up the current scheduled broadcaster."),
		new Memory("World Broadcast", "Radio Taiwan Int. via WRMI", 15770.0, "AM", "Spanish relay window varies; no station lock."),
		new Memory("World Broadcast", "RNZ Pacific · 41 m", 7390.0, "AM", "Try a KiwiSDR in New Zealand; check On Air for the analog window."),
		new Memory("World Broadcast", "RNZ Pacific · 22 m", 13690.0, "AM", "Try an Oceania receiver; analog frequency and schedule may change seasonally."),
		new Memory("World Broadcast", "RNZ Pacific · 16 m", 17675.0, "AM", "Higher-band candidate; check On Air and start in Oceania."),
		new Memory("World Broadcast", "Spanish-language band check", 9420.0, "AM", "Joe heard Spanish here; listen for an ID before logging a station."),
		new Memory("World Broadcast", "Spanish-language check · 19 m", 15160.0, "AM", "Spanish-language dial spot. Confirm the actual station ID and schedule."),
		new Memory("AM DX", "WBZ Boston", 1030.0, "AM", "Compare Westminster with New England after dark."),
		new Memory("AM DX", "WABC New York", 770.0, "AM", "A familiar night catch from Baltimore."),
		new Memory("AM DX", "WCBS frequency / WHSQ New York", 880.0, "AM", "Listen for a current station ID; multiple co-channel stations."),
		new Memory("AM DX", "WGN Chicago", 720.0, "AM", "Nighttime skywave candidate; listen for ID."),
		new Memory("AM DX", "WSM Nashville", 650.0, "AM", "Nighttime skywave candidate; listen for ID."),
		new Memory("AM DX", "WLW Cincinnati", 700.0, "AM", "Nighttime skywave candidate; listen for ID."),
		new Memory("AM DX", "WHAS Louisville", 840.0, "AM", "Nighttime skywave candidate; listen for ID."),
		new Memory("AM DX", "KDKA Pittsburgh", 1020.0, "AM", "Nighttime skywave candidate; listen for ID."),
		new Memory("AM DX", "WTOP-era dial spot · 1500", 1500.0, "AM", "Try an East Coast receiver; listen for the current ID."),
		new Memory("AM DX", "Baltimore · 1090", 1090.0, "AM", "Local Baltimore frequencies are best with a nearby receiver."),
		new Memory("AM DX", "Baltimore · 1300", 1300.0, "AM", "Local dial checkpoint; listen for ID."),
		new Memory("AM DX", "WSB Atlanta · night candidate", 750.0, "AM", "Baltimore night-skywave check; listen for a local ID."),
		new Memory("AM DX", "WJR Detroit · night candidate", 760.0, "AM", "Night-skywave candidate; listen for a local ID."),
		new Memory("AM DX", "WBBM Chicago · night candidate", 780.0, "AM", "Night-skywave candidate; listen for a local ID."),
		new Memory("AM DX", "WHAM Rochester · night candidate", 1180.0, "AM", "Night-skywave candidate; listen for a local ID."),
		new Memory("AM DX", "Baltimore · 1400 dial spot", 1400.0, "AM", "Crowded channel. Try a receiver close to the station and listen for the ID."),
		new Memory("AM DX", "Westminster · 1470 dial spot", 1470.0, "AM", "Joe heard music here; WTTR is a candidate, not a confirmed catch."),
		new Memory("Time & Propagation", "WWV · 2.5 MHz", 2500.0, "AM", "Colorado. Lower frequencies often favor night reception."),
		new Memory("Time & Propagation", "WWV / WWVH · 5 MHz", 5000.0, "AM", "Compare East and West Coast receivers."),
		new Memory("Time & Propagation", "WWV / WWVH · 10 MHz", 10000.0, "AM", "Start here to compare antennas; listen for voice IDs."),
		new Memory("Time & Propagation", "WWV / WWVH · 15 MHz", 15000.0, "AM", "A higher-frequency daytime check."),
		new Memory("Time & Propagation", "WWV · 20 MHz", 20000.0, "AM", "A useful upper-HF daytime check."),
		new Memory("Time & Propagation", "WWV · 25 MHz", 25000.0, "AM", "Experimental service; reception and operation vary."),
		new Memory("Weatherfax", "NMF Boston · 4235", 4233.1, "USB", "Carrier 4235 kHz. USB dial offset −1.9 kHz. Open Fax / SSTV before the chart."),
		new Memory("Weatherfax", "NMF Boston · 6340.5", 6338.6, "USB", "Carrier 6340.5 kHz. Try in the evening."),
		new Memory("Weatherfax", "NMF Boston · 9110", 9108.1, "USB", "Carrier 9110 kHz. Open Fax / SSTV before the chart."),
		new Memory("Weatherfax", "NMF Boston · 12750", 12748.1, "USB", "Carrier 12750 kHz. Daytime candidate."),
		new Memory("Weatherfax", "NOJ Kodiak · 8459", 8457.1, "USB", "Carrier 8459 kHz. Try a receiver in Alaska or on the Pacific coast."),
		new Memory("Weatherfax", "NMG New Orleans · 8503.9", 8502.0, "USB", "Carrier 8503.9 kHz. Try an antenna looking south."),
		new Memory("Weatherfax", "NMC Point Reyes · 8682", 8680.1, "USB", "Carrier 8682 kHz. Try Point Reyes or Half Moon Bay."),
		new Memory("Weatherfax", "NMG New Orleans · 4317.9", 4316.0, "USB", "USB dial is 1.9 kHz below the carrier. Use Fax / SSTV for the chart."),
		new Memory("Weatherfax", "NMG New Orleans · 12789.9", 12788.0, "USB", "Daylight candidate; use Fax / SSTV at the scheduled transmission time."),
		new Memory("Weatherfax", "NMG New Orleans · 17146.4", 17144.5, "USB", "NOAA publishes a daytime slot; try a Gulf-region receiver."),
		new Memory("Weatherfax", "NMC Point Reyes · 4346", 4344.1, "USB", "Try a Pacific-region receiver at night; tune the USB dial offset."),
		new Memory("Weatherfax", "NMC Point Reyes · 12786", 12784.1, "USB", "Try a Point Reyes or Half Moon Bay receiver when the chart is scheduled."),
		new Memory("Weatherfax", "NMC Point Reyes · 17151.2", 17149.3, "USB", "Higher-band chart candidate; try a receiver on the Pacific coast."),
		new Memory("Weatherfax", "NMC Point Reyes · 22527", 22525.1, "USB", "Higher-band chart candidate; check the NOAA broadcast slot."),
		new Memory("Ham HF", "80 m · voice", 3850.0, "LSB", "Activity spot, not a scheduled net."),
		new Memory("Ham HF", "40 m · voice", 7220.0, "LSB", "Activity spot, not a scheduled net."),
		new Memory("Ham HF", "40 m · QRP voice", 7285.0, "LSB", "A listening starting point; activity varies."),
		new Memory("Ham HF", "20 m · voice", 14250.0, "USB", "Try afternoon or a different continent."),
		new Memory("Ham HF", "17 m · voice", 18150.0, "USB", "A listening starting point; activity varies."),
		new Memory("Ham HF", "15 m · voice", 21300.0, "USB", "Higher band; try when propagation is open."),
		new Memory("Ham HF", "10 m · USB calling", 28400.0, "USB", "A tuning starting point, not a guaranteed signal."),
		new Memory("Digital Modes", "80 m FT8", 3573.0, "USB", "External decoder required."),
		new Memory("Digital Modes", "40 m FT8", 7074.0, "USB", "A reliable place to hear digital tones when the band is open."),
		new Memory("Digital Modes", "30 m FT8", 10136.0, "USB", "External decoder required."),
		new Memory("Digital Modes", "20 m FT8", 14074.0, "USB", "External decoder required."),
		new Memory("Digital Modes", "17 m FT8", 18100.0, "USB", "External decoder required."),
		new Memory("Digital Modes", "15 m FT8", 21074.0, "USB", "External decoder required."),
		new Memory("Digital Modes", "12 m FT8", 24915.0, "USB", "External decoder required."),
		new Memory("Digital Modes", "10 m FT8", 28074.0, "USB", "External decoder required."),
		new Memory("SSTV", "20 m analog SSTV", 14230.0, "USB", "Open Fax / SSTV and arm SSTV before the first tones. Intermittent activity."),
		new Memory("SSTV", "40 m analog SSTV", 7171.0, "LSB", "Open Fax / SSTV and arm SSTV before the first tones. Intermittent activity."),
		new Memory("Marine VHF", "Marine 16 · calling and distress", 156800.0, "NFM", "Receive only. Use an OpenWebRX receiver with marine-band coverage."),
		new Memory("Marine VHF", "Marine 13 · bridge to bridge", 156650.0, "NFM", "Use a receiver near the harbor with a matching VHF profile."),
		new Memory("Marine VHF", "Marine 22A · Coast Guard", 157100.0, "NFM", "Safety information broadcast channel; availability varies."),
		new Memory("Marine VHF", "Marine 09 · alternate calling", 156450.0, "NFM", "US recreational calling channel; choose a nearby marine profile."),
		new Memory("Marine VHF", "Marine 68 · recreational", 156425.0, "NFM", "US recreational working channel; traffic is intermittent."),
		new Memory("Marine VHF", "Marine 72 · intership", 156625.0, "NFM", "US non-commercial intership working channel; choose a marine profile near the harbor."),
		new Memory("NOAA Weather VHF", "NOAA Weather · Baltimore", 162400.0, "NFM", "Pikesville KEC-83. Requires a VHF receiver near Baltimore."),
		new Memory("NOAA Weather VHF", "NOAA Weather · Manassas", 162550.0, "NFM", "KHB-36. Requires a receiver with VHF coverage."),
		new Memory("NOAA Weather VHF", "NOAA Weather · Salisbury KEC-92", 162475.0, "NFM", "Delmarva; a receiver near Salisbury is best."),
		new Memory("Local Ham VHF", "2 m simplex calling", 146520.0, "NFM", "US national simplex calling frequency; listen only here."),
		new Memory("Local Ham VHF", "Mobileers repeater output", 146805.0, "NFM", "Requires an OpenWebRX server near central Maryland and the right band."),
		new Memory("After Hours", "North American pirate activity", 6925.0, "USB", "Common hunting spot; no scheduled station."),
		new Memory("After Hours", "North American pirate activity", 6950.0, "USB", "Check both USB and AM if you find a carrier."),
		new Memory("After Hours", "North American pirate activity", 6960.0, "USB", "Try evenings or weekends. Listen only."),
		new Memory("After Hours", "North American pirate activity", 6970.0, "USB", "Check nearby waterfall peaks."),
		new Memory("After Hours", "31 m band sweep", 9500.0, "AM", "Starting point for the waterfall; not a named station."),
		new Memory("After Hours", "49 m band sweep", 6100.0, "AM", "Starting point for the waterfall; not a named station."),
		new Memory("After Hours", "25 m band sweep", 11900.0, "AM", "Starting point for the waterfall; not a named station."),
		new Memory("After Hours", "Pirate band low edge", 6900.0, "USB", "A hunting spot, not a programmed broadcaster; check the waterfall."),
		new Memory("After Hours", "Pirate band alternate AM", 6925.0, "AM", "Check AM if you see a symmetric carrier."),
		new Memory("After Hours", "Pirate band alternate", 6935.0, "USB", "Evenings and weekends are listening candidates, never scheduled."),
		new Memory("After Hours", "Pirate band upper edge", 6990.0, "USB", "Check nearby waterfall signals; no scheduled station."),
		new Memory("After Hours", "The Buzzer", 4625.0, "USB", "Distinctive HF marker; start with a European receiver and expect weak reception across the Atlantic."),
		new Memory("After Hours", "The Pip · lower band", 3756.0, "USB", "HF marker listening point; try a European receiver during local darkness."),
		new Memory("After Hours", "The Pip · upper band", 5448.0, "USB", "HF marker listening point; try a European receiver during daylight."),
		new Memory("HF Utility", "New York Radio · North Atlantic 8933", 8933.0, "USB", "Intermittent aeronautical traffic; do not assume silence means the channel is inactive."),
		new Memory("HF Utility", "KPH maritime Morse · 4 MHz", 4247.0, "CW", "Historic Point Reyes coast station; check operator events."),
		new Memory("HF Utility", "KPH maritime Morse · 6 MHz", 6477.5, "CW", "Historic Point Reyes coast station; try a nearby West Coast receiver."),
		new Memory("HF Utility", "KPH maritime Morse · 8 MHz", 8642.0, "CW", "Historic Morse service; not a continuous broadcast."),
		new Memory("HF Utility", "KPH maritime Morse · 12 MHz", 12808.5, "CW", "Historic coast station; check the operator for activity."),
		new Memory("HF Utility", "KPH maritime Morse · 17 MHz", 17016.8, "CW", "Try a Pacific-region receiver and a scheduled event."),
		new Memory("Airband VHF", "BWI Tower", 119400.0, "AM", "FAA-listed tower frequency; select an airband profile near BWI."),
		new Memory("Airband VHF", "BWI airport information (ATIS)", 127800.0, "AM", "FAA-listed airport information; select an airband profile near BWI."),
		new Memory("Airband VHF", "Potomac Approach · BWI south", 119700.0, "AM", "FAA-listed practice-approach contact; select an airband profile near BWI.")
	};

	public static readonly ReceiverEntry[] Featured = new ReceiverEntry[50]
	{
		new ReceiverEntry("Westminster · Sky Loop", "http://sdr.hfunderground.com:8077", "KiwiSDR", "Maryland · Mid-Atlantic · W3HFU", 39.704, -76.974),
		new ReceiverEntry("Westminster · South Beverage", "http://sdr.hfunderground.com:8075", "KiwiSDR", "Maryland · Mid-Atlantic · W3HFU", 39.704, -76.974),
		new ReceiverEntry("Westminster · Northeast Beverage", "http://sdr.hfunderground.com:8076", "KiwiSDR", "Maryland · Mid-Atlantic · W3HFU", 39.704, -76.974),
		new ReceiverEntry("Westminster · Europe V Beam", "http://sdr.hfunderground.com:8074", "KiwiSDR", "Maryland · Mid-Atlantic · W3HFU", 39.704, -76.974),
		new ReceiverEntry("Westminster · T2FD", "http://sdr.hfunderground.com:8078", "KiwiSDR", "Maryland · Mid-Atlantic · W3HFU", 39.704, -76.974),
		new ReceiverEntry("K1RA · Warrenton", "http://kiwisdr.k1ra.us:8073", "KiwiSDR", "Virginia · Mid-Atlantic", 38.742, -77.798),
		new ReceiverEntry("K3FEF · Milford", "http://kiwisdr.k3fef.com:8073", "KiwiSDR", "Pennsylvania · Mid-Atlantic", 41.326, -74.922),
		new ReceiverEntry("W2NAF · Spring Brook", "http://w2naf.com:8073", "KiwiSDR", "Pennsylvania · Mid-Atlantic", 41.335, -75.601),
		new ReceiverEntry("W3PIE · Uniontown", "http://w3piesdr.ddns.net:8073", "KiwiSDR", "Pennsylvania · Mid-Atlantic", 39.87, -79.639),
		new ReceiverEntry("K2RH · New Jersey", "http://sdr.k2rh.radio:8072", "KiwiSDR", "New Jersey · Mid-Atlantic", 39.753, -74.223),
		new ReceiverEntry("W1NT · Newton", "http://w1nt.onthewifi.com:8073", "KiwiSDR", "New Hampshire · New England", 42.867, -71.004),
		new ReceiverEntry("VE3HOA · Ottawa", "http://ve3hoa.ddns.net:8073", "KiwiSDR", "Ontario · Canada", 45.27, -76.05),
		new ReceiverEntry("W2DB · Crowley", "http://sdr.ddns.net:8073", "KiwiSDR", "Texas · Central US", 32.6, -97.376),
		new ReceiverEntry("KPH · Point Reyes", "http://kphsdr.com:8072", "KiwiSDR", "California · Pacific US", 38.096, -122.948),
		new ReceiverEntry("Kaʻena Point · Oʻahu", "http://72.250.70.87:8073", "KiwiSDR", "Hawaiʻi · Receiverbook listing; availability not checked", 21.57, -158.25),
		new ReceiverEntry("AI6VN/KH6 · Maui", "http://kiwi.mauisdr.com", "KiwiSDR", "Hawaiʻi · operator-listed; limited slots", 20.997, -156.568),
		new ReceiverEntry("KFS · Half Moon Bay omni", "http://kiwisdr.kfsdr.com:8073", "KiwiSDR", "California · Pacific US", 37.39, -122.41),
		new ReceiverEntry("KFS · Half Moon Bay southwest", "http://kiwisdr.kfsdr.com:8075", "KiwiSDR", "California · Pacific US", 37.384, -122.414),
		new ReceiverEntry("TF3GZ · Kópavogur", "http://kop.utvarp.com", "KiwiSDR", "Iceland · North Atlantic", 64.082, -21.803),
		new ReceiverEntry("Krókur · Sauðárkrókur", "http://krokur.utvarp.com", "KiwiSDR", "Iceland · North Atlantic", 65.746, -19.639),
		new ReceiverEntry("GW0KIG · Merthyr Tydfil", "http://gw0kig.ddns.net:8073", "KiwiSDR", "Wales · United Kingdom · Europe", 51.73, -3.37),
		new ReceiverEntry("IW2KPL · Bergamo", "http://www.dxcluster.world:8073", "KiwiSDR", "Italy · Europe", 45.69, 9.66),
		new ReceiverEntry("UTwente · Enschede", "http://websdr.ewi.utwente.nl:8901", "WebSDR", "Netherlands · Europe", 52.24, 6.85),
		new ReceiverEntry("TWR · Nairobi", "http://nbo.twrmon.net:8073", "KiwiSDR", "Kenya · Africa", -1.3, 36.8),
		new ReceiverEntry("TWR · Johannesburg", "http://jnb.twrmon.net:8073", "KiwiSDR", "South Africa", -26.13, 28.2),
		new ReceiverEntry("JH1PGF · Tokyo", "http://kiwisdr.hirokinet.com:8073", "KiwiSDR", "Japan · Asia", 35.773, 139.804),
		new ReceiverEntry("JQ3JPN · Osaka", "http://nr601sdrnet.ddns.net:4400", "KiwiSDR", "Japan · Asia", 34.859, 135.514),
		new ReceiverEntry("Nara Network · Sapporo", "https://sdr.naranetwork.com", "OpenWebRX", "Japan · Asia", 43.03, 141.19),
		new ReceiverEntry("VK2ATZ · Teralba", "http://vk2atz.proxy.kiwisdr.com:8073", "KiwiSDR", "New South Wales · Australia · Oceania", -32.962, 151.607),
		new ReceiverEntry("PT2FHC · Brasília", "http://kiwibsb1.proxy.kiwisdr.com:8073", "KiwiSDR", "Brazil · South America", -15.71, -47.82),
		new ReceiverEntry("Itapeva · São Paulo", "http://itapeva.websdr.com.br:8973", "KiwiSDR", "Brazil · South America", -23.704, -48.889),
		new ReceiverEntry("CE3PBR · Santiago", "http://ce3pbr.proxy.kiwisdr.com:8073", "KiwiSDR", "Chile · South America", -33.457, -70.671),
		new ReceiverEntry("LU8MIL · Mendoza", "http://lu8mil.ddns.net:8073", "KiwiSDR", "Argentina · South America", -32.87, -68.84),
		new ReceiverEntry("WL5N · Fairbanks", "http://northernfrontier.proxy.kiwisdr.com:8073", "KiwiSDR", "Alaska · US", 64.918, -147.557),
		new ReceiverEntry("EA2RCF · Vitoria-Gasteiz", "http://kiwi.ea2rcf.org:8073", "KiwiSDR", "Spain · Europe", 42.859, -2.682),
		new ReceiverEntry("Coimbra", "http://hjf2014.ddns.net:8073", "KiwiSDR", "Portugal · Europe", 40.212, -8.427),
		new ReceiverEntry("EI6IZ · Castlebar", "http://kiwi.minish.org:8073", "KiwiSDR", "Ireland · Europe", 53.84, -9.37),
		new ReceiverEntry("WB2SRI · Georgetown", "http://dupont.proxy.kiwisdr.com:8073", "KiwiSDR", "Washington DC · Mid-Atlantic", 38.91, -77.047),
		new ReceiverEntry("NA5B · Washington area", "http://na5b.com:8073", "KiwiSDR", "Virginia · Washington DC area · Mid-Atlantic", 38.767, -77.215),
		new ReceiverEntry("N2YO · Chantilly", "http://kiwisdr.n2yo.net:8073", "KiwiSDR", "Virginia · Mid-Atlantic", 38.896, -77.478),
		new ReceiverEntry("WF4V · Lorton", "http://21238.proxy.kiwisdr.com:8073", "KiwiSDR", "Virginia · Mid-Atlantic", 38.72, -77.23),
		new ReceiverEntry("KU4BY · Elizabeth City", "http://kiwisdr.ku4by.com:8073", "KiwiSDR", "North Carolina · Coastal", 36.25, -76.22),
		new ReceiverEntry("K4MJV · Hampton Roads", "https://sdr.k4mjv.com", "OpenWebRX", "Virginia · Coastal · Experimental native", 36.7, -76.23),
		new ReceiverEntry("N2UGS · Buffalo", "http://n2ugs.ddns.net:8073", "OpenWebRX", "New York · Great Lakes · Experimental native", 42.973, -78.766),
		new ReceiverEntry("GM8XBZ · Argyll", "http://argyllsdr.ddns.net:8073", "KiwiSDR", "Scotland · United Kingdom · Europe", 55.91, -5.24),
		new ReceiverEntry("Flores · Azores", "http://22561.proxy.kiwisdr.com:8073", "KiwiSDR", "Portugal · North Atlantic", 39.445, -31.164),
		new ReceiverEntry("DX6RAN · Negros Occidental", "http://rick-kiwi.ddns.net:8073", "KiwiSDR", "Philippines · Southeast Asia", 10.724, 122.973),
		new ReceiverEntry("VK6 · Mount Barker", "http://22378.proxy.kiwisdr.com:8073", "KiwiSDR", "Western Australia · Oceania", -34.621, 117.579),
		new ReceiverEntry("ZL7DX · Chatham Islands", "http://zl7dx.proxy.kiwisdr.com:8073", "KiwiSDR", "New Zealand · Pacific · Oceania", -43.962, -176.498),
		new ReceiverEntry("Marahau · Tasman", "http://kiwisdr.owdjim.gen.nz:8073", "KiwiSDR", "New Zealand · Oceania", -41.006, 173.01)
	};

	public static List<Preset> FillFavorites(IEnumerable<Preset> existing, bool seeded)
	{
		List<Preset> list = existing.ToList();
		if (seeded)
		{
			return list;
		}
		HashSet<QuickDial> hashSet = list.Select((Preset x) => new QuickDial(x.Khz, x.Mode)).ToHashSet();
		Preset[] starterFavorites = StarterFavorites;
		foreach (Preset preset in starterFavorites)
		{
			if (hashSet.Add(new QuickDial(preset.Khz, preset.Mode)))
			{
				list.Add(preset);
			}
		}
		return list;
	}

	public static Preset[] ScanEntries(IEnumerable<Preset> source, bool openWebRx, double centerHz, double spanHz)
	{
		if (openWebRx && (!double.IsFinite(centerHz) || !double.IsFinite(spanHz) || spanHz <= 0.0))
		{
			return Array.Empty<Preset>();
		}
		return source.Where(delegate(Preset p)
		{
			bool flag = double.IsFinite(p.Khz) && p.Khz >= 10.0 && ((!openWebRx) ? (p.Khz <= 30000.0) : (p.Khz <= 6000000.0 && Math.Abs(p.Khz * 1000.0 - centerHz) <= spanHz / 2.0));
			if (flag)
			{
				bool flag2;
				switch (p.Mode)
				{
				case "AM":
				case "USB":
				case "LSB":
				case "CW":
				case "NFM":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag = flag2;
			}
			return flag;
		}).DistinctBy((Preset p) => new QuickDial(p.Khz, p.Mode)).ToArray();
	}
}
