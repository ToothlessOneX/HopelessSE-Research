
1) CurveMapper: custom Matlab software 
	Purpose: digitize fish midlines from high-speed video sequences
	Dependent files: video sequences (available upon request)


2) Kinematics.R; r code 
	Purpose: - create a kinematic dataset from adjusted fish midlines ("Megakine.xlsx")
		 - Produce figures of fish swimming midlines and kinematics.
	Dependent files: MidlinesAdj.csv, Multi-species spreadsheet.xlsx, Swimmingmode.xlsx, elsa_phaseEnv.csv, elsa_clipID.csv

3) Analysis.Rmd: r Markdown document (opens in Rstudio - ideally by creating a R project of the same name).
	Purpose: - merge kinematics and morphometric datasets ("MegakineMorpho.xlsx")
		 - perform multidimensional analysis of fish kinematics and swimming modes
		 - produce figures
	Dependent files: Megakine.csv, Swimmingmodes.csv,resultsMeansSE.csv, MegakineTree.netwick

