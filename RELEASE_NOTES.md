# FS-20 Vortex Family 0.7.6.8

## 0.7.6.8 Revision 2 · Two-row variant selector

Opening the FS-20 tile now shows all ten variants in two rows of five, in the existing order. The grid rearranges itself as variants are hidden in F1. Directional navigation follows the grid, and selecting a variant opens its regular aircraft preview.

[Download Revision 2](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/download/fs20-v0.7.6.8/FS-20-Vortex-Family-0.7.6.8-r2.zip) · [Source archive](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/download/fs20-v0.7.6.8/FS-20-Vortex-Family-0.7.6.8-r2-source.zip) · [SHA-256 checksums](https://github.com/jptecr2314/FS-20-Vortex-Family/releases/download/fs20-v0.7.6.8/SHA256SUMS-0.7.6.8-r2.txt)

## FS-20EX joins the Vortex family

The FS-20EX builds on the Strike Vortex with two engines that each deliver **75% more nominal thrust** than the FS-20E. Its exhaust nozzles vector independently, and the inner and outer flaperons split into two moving surfaces on each wing. The EX is available from the FS-20 tile and has its own variant toggle in F1.

Its combat AI uses afterburner to regain speed when a target pulls away, then steadies the gun sight by damping pitch corrections as the aim settles. When it has room for a post-stall reversal, it can recover and return to the chase. These behaviors are part of the EX's standard AI in regular missions.

In the offline chase against a KR-67 Ifrit at full afterburner, the EX was closing the gap at **1,497 km/h** after 26 seconds. A separate run confirmed that the standard combat pilot could complete the reversal and resume pursuit.

## FS-20E Strike Vortex

The tandem canopy now has a cleaner profile over the rear seat. The intake ducts have darker liners that receive shadows, and missing surfaces around the intakes, exhausts and airbrake have been restored. A matte finish removes the bright patches above the nozzles. Existing liveries keep their UV layout.

## FQ-20A

The drone's AI now releases control after a fatal hit, major structural failure or a crash. It can keep flying after minor damage, and an intact drone can still be handed over to the AI when you disconnect.

## Install

Requires **Nuclear Option 0.34.6**, **BepInEx 5** and **Blueprinter 2.1.1 or newer**. The selector was tested in an offline session, including filtered layouts and opening the EX preview from the second row.
