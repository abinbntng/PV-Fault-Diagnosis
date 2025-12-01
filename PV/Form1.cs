using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Windows.Forms;
using System.Windows.Forms.DataVisualization.Charting;

namespace PV
{
    public partial class Form1 : Form
    {
        private Button btnStart, btnReset;

        private TrackBar tbTemp, tbTime, tbVoltGain, tbCurrGain, tbVibGain;
        private Label lblTempVal, lblTimeVal, lblVoltGainVal, lblCurrGainVal, lblVibGainVal;

        private GroupBox gbTime, gbFreq, gbS, gbZ;
        private Chart[] chartsTime = new Chart[5];
        private Chart[] chartsFreq = new Chart[5];
        private Chart chartS, chartZ;

        private PictureBox pb3D;

        private Label[] lblTimeFreqInfo = new Label[5];
        private Label[] lblFreqFsInfo = new Label[5];
        private Label lblSFreqInfo;

        private Timer timer;
        private bool isRunning = false;
        private double elapsed = 0;
        private double phaseShift = 0;

        private const string DESIGN_IMAGE_FILE = "PV_3D_Design.png";

        // Temperature sensor
        private const double V_OFFSET = 0.5;        
        private const double SCALE_FACTOR = 0.01;   
        private const double RT = 16700.0;          
        private const double CT = 1.8e-9;           
        private const double F_C_TEMP = 500e3;      
        private const double FS_TEMP = 1e6;         

        // Irradiance sensor
        private const double G_MAX = 1000.0;        
        private const double G_STC = 1000.0;        
        private const double T_RISE = 21600.0;
        private const double T_PEAK = 46800.0;
        private const double T_SUNSET = 64800.0;
        private const double T_DAY = T_SUNSET - T_RISE;
        private const double C_SHAPE = 5.0;
        private const double F_C_IRR = 15.0;        
        private const double FS_IRR = 100.0;        

        // Current sensor 
        private const double ISC_STC = 9.81;        
        private const double ALPHA_ISC = 0.0006;    
        private const double T_STC = 25.0;          
        private const double ACS_VCC = 5.0;         
        private const double ACS_V_OFF = ACS_VCC / 2.0;
        private const double ACS_SENS = 0.1;        
        private const double F_C_CURR = 80e3;       
        private const double FS_CURR = 200e3;       

        // Voltage sensor
        private const double VOC_S = 21.6;          
        private const double KOC = -0.0023;         
        private const double HALL_V_OFF = 2.5;      
        private const double HALL_SENS = 0.04;      
        private const double F_C_VOLT = 1e6;        
        private const double FS_VOLT = 5e6;         

        // Vibration sensor
        private const double K_VIB_BASE = 0.01;     
        private const double F_C_VIB = 260.0;       
        private const double FS_VIB = 1000.0;       

        private const double TAU_PV_BASE = 0.5;   

        private const int FFT_N = 256;           

        private double[] bufTemp = new double[FFT_N];
        private double[] bufIrr = new double[FFT_N];
        private double[] bufVolt = new double[FFT_N];
        private double[] bufCurr = new double[FFT_N];
        private double[] bufVib = new double[FFT_N];
        private int fftIndex = 0;
        private bool fftFilled = false;

        public Form1()
        {
            InitializeComponent(); 
        }

        private void Form1_Load(object sender, EventArgs e)
        {
            Text = "PV Fault Diagnosis Simulator";
            Width = 1400;
            Height = 950;
            BackColor = Color.White;
            AutoScroll = true;
            StartPosition = FormStartPosition.CenterScreen;

            InitializeLayout();
            LoadDesignImage();   

            timer = new Timer();
            timer.Interval = 100;
            timer.Tick += Timer_Tick;

            ResetInputs();
        }

        private void InitializeLayout()
        {
            int controlPanelWidth = 260;
            int chartWidth = 380;
            int chartHeight = 130;
            int slotHeight = chartHeight + 30;

            Panel panelLeft = new Panel()
            {
                Location = new Point(10, 10),
                Size = new Size(controlPanelWidth, 880),
                BackColor = Color.White
            };
            Controls.Add(panelLeft);

            Label lblTitle = new Label()
            {
                Text = "PV FAULT DIAGNOSIS",
                Font = new Font("Arial", 12, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(10, 10)
            };
            panelLeft.Controls.Add(lblTitle);

            btnStart = new Button()
            {
                Text = "START",
                BackColor = Color.LimeGreen,
                ForeColor = Color.Black,
                Location = new Point(10, 40),
                Size = new Size(90, 30)
            };
            btnStart.Click += delegate
            {
                if (!isRunning)
                {
                    isRunning = true;
                    btnStart.Text = "RUNNING...";
                    btnStart.BackColor = Color.YellowGreen;
                    ClearAllCharts();
                    elapsed = 0;
                    phaseShift = 0;
                    fftIndex = 0;
                    fftFilled = false;
                    timer.Start();
                }
            };
            panelLeft.Controls.Add(btnStart);

            btnReset = new Button()
            {
                Text = "RESET",
                BackColor = Color.Red,
                ForeColor = Color.White,
                Location = new Point(110, 40),
                Size = new Size(90, 30)
            };
            btnReset.Click += delegate
            {
                isRunning = false;
                timer.Stop();
                btnStart.Text = "START";
                btnStart.BackColor = Color.LimeGreen;
                ResetInputs();
                ClearAllCharts();
            };
            panelLeft.Controls.Add(btnReset);

            int sensorTop = 80;
            int sensorBlockHeight = 150;

            CreateSensorBlock(
                panelLeft,
                "TEMPERATURE",
                "V_T(t) = 0.5 + 0.01·T(t)\n" +
                "f_T(t) = V_T(t)/(10·R_T·C_T)",
                "T (°C):",
                -40, 120, 25,
                sensorTop,
                out tbTemp,
                out lblTempVal
            );

            sensorTop += sensorBlockHeight;
            CreateSensorBlock(
                panelLeft,
                "IRRADIANCE",
                "G(t) = G_max·f̃((t - t_rise)/T_day)",
                "Jam (6–18):",
                6, 18, 12,
                sensorTop,
                out tbTime,
                out lblTimeVal
            );

            sensorTop += sensorBlockHeight;
            CreateSensorBlock(
                panelLeft,
                "VOLTAGE",
                "V_oc(t) = [V_OC,S + K_OC·(T - T_STC)]·(G/G_STC)\n" +
                "V_sensor(t) = k_V·V_oc(t)",
                "k_V (%):",
                50, 150, 100,
                sensorTop,
                out tbVoltGain,
                out lblVoltGainVal
            );

            sensorTop += sensorBlockHeight;
            CreateSensorBlock(
                panelLeft,
                "CURRENT",
                "I_PV(t) = (G/G_STC)·[I_SC,STC + α_ISC·(T - T_STC)]\n" +
                "V_ACS(t) = V_off + k_I·S_I·I_PV(t)",
                "k_I (%):",
                50, 150, 100,
                sensorTop,
                out tbCurrGain,
                out lblCurrGainVal
            );

            sensorTop += sensorBlockHeight;
            CreateSensorBlock(
                panelLeft,
                "VIBRATION",
                "V_vib(t) = K_vib·|I_PV(t)|",
                "K_vib (%):",
                50, 150, 100,
                sensorTop,
                out tbVibGain,
                out lblVibGainVal
            );

            tbTemp.Scroll += delegate { lblTempVal.Text = tbTemp.Value.ToString(); };
            tbTime.Scroll += delegate { lblTimeVal.Text = tbTime.Value.ToString(); };
            tbVoltGain.Scroll += delegate { lblVoltGainVal.Text = tbVoltGain.Value.ToString(); };
            tbCurrGain.Scroll += delegate { lblCurrGainVal.Text = tbCurrGain.Value.ToString(); };
            tbVibGain.Scroll += delegate { lblVibGainVal.Text = tbVibGain.Value.ToString(); };

            gbTime = new GroupBox()
            {
                Text = "DOMAIN WAKTU",
                Location = new Point(panelLeft.Right + 10, 10),
                Size = new Size(chartWidth + 20, 5 * slotHeight + 20)
            };
            Controls.Add(gbTime);

            string[] namesTime =
            {
                "Temperature Sensor", "Irradiance Sensor",
                "Voltage Sensor", "Current Sensor", "Vibration Sensor"
            };

            for (int i = 0; i < 5; i++)
            {
                int topChart = 20 + i * slotHeight;
                chartsTime[i] = CreateChart(namesTime[i], "Time (s)", "Value");
                chartsTime[i].Size = new Size(chartWidth, chartHeight);
                chartsTime[i].Location = new Point(10, topChart);
                gbTime.Controls.Add(chartsTime[i]);

                lblTimeFreqInfo[i] = new Label()
                {
                    AutoSize = true,
                    Font = new Font("Arial", 8, FontStyle.Italic),
                    Location = new Point(15, topChart + chartHeight + 2)
                };
                gbTime.Controls.Add(lblTimeFreqInfo[i]);
            }

            lblTimeFreqInfo[0].Text = "f_c Temperature = " + (F_C_TEMP / 1000.0).ToString("F0") + " kHz";
            lblTimeFreqInfo[1].Text = "f_c Irradiance = " + F_C_IRR.ToString("F0") + " Hz";
            lblTimeFreqInfo[2].Text = "f_c Voltage = " + (F_C_VOLT / 1e6).ToString("F0") + " MHz";
            lblTimeFreqInfo[3].Text = "f_c Current = " + (F_C_CURR / 1000.0).ToString("F0") + " kHz";
            lblTimeFreqInfo[4].Text = "f_c Vibration = " + F_C_VIB.ToString("F0") + " Hz";

            gbFreq = new GroupBox()
            {
                Text = "DOMAIN FREKUENSI (FFT)",
                Location = new Point(gbTime.Right + 10, 10),
                Size = new Size(chartWidth + 20, gbTime.Height)
            };
            Controls.Add(gbFreq);

            string[] namesFreq =
            {
                "Temperature Sensor (FFT)",
                "Irradiance Sensor (FFT)",
                "Voltage Sensor (FFT)",
                "Current Sensor (FFT)",
                "Vibration Sensor (FFT)"
            };

            for (int i = 0; i < 5; i++)
            {
                int topChart = 20 + i * slotHeight;
                chartsFreq[i] = CreateChart(namesFreq[i], "Frequency (Hz)", "Magnitude");
                chartsFreq[i].Size = new Size(chartWidth, chartHeight);
                chartsFreq[i].Location = new Point(10, topChart);
                gbFreq.Controls.Add(chartsFreq[i]);

                lblFreqFsInfo[i] = new Label()
                {
                    AutoSize = true,
                    Font = new Font("Arial", 8, FontStyle.Italic),
                    Location = new Point(15, topChart + chartHeight + 2)
                };
                gbFreq.Controls.Add(lblFreqFsInfo[i]);
            }

            lblFreqFsInfo[0].Text = "f_s Temperature = " + (FS_TEMP / 1e6).ToString("F1") + " MHz";
            lblFreqFsInfo[1].Text = "f_s Irradiance = " + FS_IRR.ToString("F0") + " Hz";
            lblFreqFsInfo[2].Text = "f_s Voltage = " + (FS_VOLT / 1e6).ToString("F1") + " MHz";
            lblFreqFsInfo[3].Text = "f_s Current = " + (FS_CURR / 1000.0).ToString("F0") + " kHz";
            lblFreqFsInfo[4].Text = "f_s Vibration = " + FS_VIB.ToString("F0") + " Hz";

            int panelRightX = gbFreq.Right + 10;
            int panel3DHeight = 240;
            int panelS_Z_Width = 340;

            Panel panel3D = new Panel()
            {
                Location = new Point(panelRightX, 10),
                Size = new Size(panelS_Z_Width, panel3DHeight),
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White
            };
            Controls.Add(panel3D);

            pb3D = new PictureBox();
            pb3D.Dock = DockStyle.Fill;
            pb3D.SizeMode = PictureBoxSizeMode.Zoom;
            pb3D.BackColor = Color.White;
            panel3D.Controls.Add(pb3D);

            Label lblTotalEq = new Label()
            {
                Text = "PERSAMAAN MATEMATIS SENSOR SECARA KESELURUHAN:\n" +
                       "I_PV(t) = (G(t)/G_STC) · [I_SC,STC + α_ISC·(T(t) - T_STC)]",
                Font = new Font("Arial", 9, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(panelRightX, panel3D.Bottom + 10)
            };
            Controls.Add(lblTotalEq);

            int startY = lblTotalEq.Bottom + 10;

            gbS = new GroupBox()
            {
                Text = "DOMAIN S (S-Plane I_PV(s))",
                Location = new Point(panelRightX, startY),
                Size = new Size(panelS_Z_Width, 250)
            };
            Controls.Add(gbS);

            chartS = CreateChart("S-Plane (Pole H(s))", "σ (Real)", "jω (Imag)");
            chartS.Size = new Size(panelS_Z_Width - 20, 190);
            chartS.Location = new Point(10, 25);
            gbS.Controls.Add(chartS);

            lblSFreqInfo = new Label()
            {
                Text = "H(s) = K(T,G)/(τ(T,G)s + 1)  —  pole only",
                Font = new Font("Arial", 8, FontStyle.Italic),
                AutoSize = true,
                Location = new Point(15, chartS.Bottom + 2)
            };
            gbS.Controls.Add(lblSFreqInfo);

            gbZ = new GroupBox()
            {
                Text = "DOMAIN Z (Z-Plane I_PV(z))",
                Location = new Point(panelRightX, gbS.Bottom + 10),
                Size = new Size(panelS_Z_Width, 250)
            };
            Controls.Add(gbZ);

            chartZ = CreateChart("Z-Plane (Pole & Zero)", "Re{z}", "Im{z}");
            chartZ.Size = new Size(panelS_Z_Width - 20, 190);
            chartZ.Location = new Point(10, 25);
            gbZ.Controls.Add(chartZ);
        }

        private void LoadDesignImage()
        {
            if (pb3D == null) return;

            try
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                string imgPath = Path.Combine(exeDir, DESIGN_IMAGE_FILE);

                if (File.Exists(imgPath))
                {
                    pb3D.Image = Image.FromFile(imgPath);
                }
                else
                {
                    Bitmap bmp = new Bitmap(pb3D.Width > 1 ? pb3D.Width : 400,
                                            pb3D.Height > 1 ? pb3D.Height : 200);
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.LightGray);
                        string msg = "Image \"" + DESIGN_IMAGE_FILE + "\"\nnot found in exe folder.";
                        using (Font f = new Font("Arial", 10, FontStyle.Italic))
                        {
                            SizeF sz = g.MeasureString(msg, f);
                            g.DrawString(msg, f, Brushes.DimGray,
                                (bmp.Width - sz.Width) / 2f,
                                (bmp.Height - sz.Height) / 2f);
                        }
                    }
                    pb3D.Image = bmp;
                }
            }
            catch
            {
            }
        }

        private void CreateSensorBlock(
            Panel parent,
            string title,
            string eqText,
            string paramLabelText,
            int tbMin,
            int tbMax,
            int tbDefault,
            int top,
            out TrackBar trackBar,
            out Label lblVal)
        {
            int left = 10;
            Label lblTitle = new Label()
            {
                Text = title,
                Font = new Font("Arial", 9, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(left, top)
            };
            parent.Controls.Add(lblTitle);

            Label lblEq = new Label()
            {
                Text = "Persamaan:\n" + eqText,
                Font = new Font("Arial", 8, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(left, top + 18)
            };
            parent.Controls.Add(lblEq);

            Label lblParam = new Label()
            {
                Text = paramLabelText,
                Font = new Font("Arial", 8, FontStyle.Regular),
                AutoSize = true,
                Location = new Point(left, top + 60)
            };
            parent.Controls.Add(lblParam);

            trackBar = new TrackBar()
            {
                Minimum = tbMin,
                Maximum = tbMax,
                Value = tbDefault,
                TickFrequency = (tbMax - tbMin) / 4,
                SmallChange = 1,
                LargeChange = 1,
                Width = 200,
                Location = new Point(left, top + 80)
            };
            parent.Controls.Add(trackBar);

            lblVal = new Label()
            {
                Text = trackBar.Value.ToString(),
                Font = new Font("Arial", 8, FontStyle.Italic),
                AutoSize = true,
                Location = new Point(left + 210, top + 85)
            };
            parent.Controls.Add(lblVal);
        }

        private void ResetInputs()
        {
            if (tbTemp == null) return;

            tbTemp.Value = 25;
            tbTime.Value = 12;
            tbVoltGain.Value = 100;
            tbCurrGain.Value = 100;
            tbVibGain.Value = 100;

            lblTempVal.Text = tbTemp.Value.ToString();
            lblTimeVal.Text = tbTime.Value.ToString();
            lblVoltGainVal.Text = tbVoltGain.Value.ToString();
            lblCurrGainVal.Text = tbCurrGain.Value.ToString();
            lblVibGainVal.Text = tbVibGain.Value.ToString();
        }

        private Chart CreateChart(string title, string xAxisTitle, string yAxisTitle)
        {
            Chart chart = new Chart();
            chart.BackColor = Color.White;

            ChartArea area = new ChartArea();
            area.AxisX.Title = xAxisTitle;
            area.AxisX.MajorGrid.LineColor = Color.LightGray;
            area.AxisY.Title = yAxisTitle;
            area.AxisY.MajorGrid.LineColor = Color.LightGray;
            area.AxisY.LabelStyle.Format = "0.00";
            chart.ChartAreas.Add(area);

            chart.Titles.Add(new Title(title, Docking.Top,
                new Font("Arial", 10, FontStyle.Regular), Color.Black));
            chart.Legends.Clear();
            return chart;
        }

        private void ClearAllCharts()
        {
            foreach (Chart c in chartsTime.Concat(chartsFreq))
            {
                if (c != null) c.Series.Clear();
            }
            if (chartS != null) chartS.Series.Clear();
            if (chartZ != null) chartZ.Series.Clear();
        }

        private double CalculateIrradianceFactor(double tSec)
        {
            if (tSec < T_RISE || tSec > T_SUNSET)
                return 0.0;

            double chi = (tSec - T_RISE) / T_DAY;
            double xp = (T_PEAK - T_RISE) / T_DAY;

            double alpha = 1.0 + (C_SHAPE - 2.0) * xp;
            double beta = 1.0 + (C_SHAPE - 2.0) * (1.0 - xp);

            double f_chi = Math.Pow(chi, alpha - 1.0) * Math.Pow(1.0 - chi, beta - 1.0);
            double f_xp = Math.Pow(xp, alpha - 1.0) * Math.Pow(1.0 - xp, beta - 1.0);

            if (f_xp == 0) return 0.0;
            double f_tilde = f_chi / f_xp;

            return G_MAX * f_tilde;
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            if (!isRunning) return;

            double temp = tbTemp.Value;
            double jam = tbTime.Value;
            double kV = tbVoltGain.Value / 100.0;
            double kI = tbCurrGain.Value / 100.0;
            double kVibGain = tbVibGain.Value / 100.0;

            double tSec = jam * 3600.0;

            elapsed += 0.1;
            phaseShift += 0.2;

            // Temperature
            double VT = V_OFFSET + SCALE_FACTOR * temp;
            double fT = VT / (10.0 * RT * CT);
            fT = Math.Max(fT, 0.0);
            double Vtmp = Math.Round(VT, 3);

            // Irradiance
            double G = Math.Round(CalculateIrradianceFactor(tSec), 3);

            // Voltage
            double Voc_noIrr = VOC_S + KOC * (temp - T_STC);
            double Voc = (G > 0) ? Voc_noIrr * (G / G_STC) : 0.0;
            double Vout = kV * Voc;
            Vout = Math.Round(Vout, 3);

            // Current (persamaan utama PV)
            double Ipv = (G / G_STC) * (ISC_STC + ALPHA_ISC * (temp - T_STC));
            Ipv = Math.Round(Ipv, 3);
            double Vacs = ACS_V_OFF + kI * ACS_SENS * Ipv; // tidak diplot

            // Vibration
            double Kvib = K_VIB_BASE * kVibGain;
            double Vvib = Math.Round(Kvib * Math.Abs(Ipv), 3);

            UpdateContinuous(chartsTime[0], elapsed, Vtmp);
            UpdateContinuous(chartsTime[1], elapsed, G);
            UpdateContinuous(chartsTime[2], elapsed, Vout);
            UpdateContinuous(chartsTime[3], elapsed, Ipv);
            UpdateContinuous(chartsTime[4], elapsed, Vvib);

            bufTemp[fftIndex] = Vtmp;
            bufIrr[fftIndex] = G;
            bufVolt[fftIndex] = Vout;
            bufCurr[fftIndex] = Ipv;
            bufVib[fftIndex] = Vvib;

            fftIndex++;
            if (fftIndex >= FFT_N)
            {
                fftIndex = 0;
                fftFilled = true;
            }

            if (!fftFilled && fftIndex < 8)
                return;

            PlotRealFFT(chartsFreq[0], bufTemp, FS_TEMP);
            PlotRealFFT(chartsFreq[1], bufIrr, FS_IRR);
            PlotRealFFT(chartsFreq[2], bufVolt, FS_VOLT);
            PlotRealFFT(chartsFreq[3], bufCurr, FS_CURR);
            PlotRealFFT(chartsFreq[4], bufVib, FS_VIB);

            double Kpv = Ipv;
            double tauEff = TAU_PV_BASE / (1.0 + 0.05 * Math.Abs(Ipv));
            PlotSPlane(chartS, Kpv, tauEff);

            PlotPoleZero(chartZ, tauEff);
        }

        private void UpdateContinuous(Chart chart, double x, double y)
        {
            if (chart.Series.Count == 0)
            {
                Series srsNew = new Series();
                srsNew.ChartType = SeriesChartType.Line;
                srsNew.BorderWidth = 2;
                chart.Series.Add(srsNew);
            }

            Series srs = chart.Series[0];
            srs.Points.AddXY(x, y);

            if (srs.Points.Count > 1000)
                srs.Points.RemoveAt(0);

            ChartArea area = chart.ChartAreas[0];
            if (x > 10)
            {
                area.AxisX.Minimum = x - 10;
                area.AxisX.Maximum = x;
            }
            else
            {
                area.AxisX.Minimum = 0;
                area.AxisX.Maximum = 10;
            }

            double ymax = Math.Max(1, srs.Points.Select(p => p.YValues[0]).DefaultIfEmpty(1).Max());
            double ymin = Math.Min(0, srs.Points.Select(p => p.YValues[0]).DefaultIfEmpty(0).Min());
            area.AxisY.Maximum = ymax * 1.2;
            area.AxisY.Minimum = ymin * 1.2;
        }

        private void PlotRealFFT(Chart chart, double[] buffer, double fs)
        {
            int N = buffer.Length;
            Complex[] X = new Complex[N];

            for (int k = 0; k < N; k++)
            {
                double real = 0.0;
                double imag = 0.0;
                for (int n = 0; n < N; n++)
                {
                    double angle = -2.0 * Math.PI * k * n / N;
                    double cos = Math.Cos(angle);
                    double sin = Math.Sin(angle);
                    real += buffer[n] * cos;
                    imag += buffer[n] * sin;
                }
                X[k] = new Complex(real, imag);
            }

            int half = N / 2;
            chart.Series.Clear();
            Series sSeries = new Series();
            sSeries.ChartType = SeriesChartType.Line;
            sSeries.BorderWidth = 2;

            for (int k = 0; k < half; k++)
            {
                double f = k * fs / N;
                double mag = X[k].Magnitude;
                sSeries.Points.AddXY(f, mag);
            }

            chart.Series.Add(sSeries);

            ChartArea area = chart.ChartAreas[0];
            area.AxisX.Minimum = 0;
            area.AxisX.Maximum = fs / 2.0;
        }

        private void PlotSPlane(Chart chart, double Kpv, double tauEff)
        {
            chart.Series.Clear();

            ChartArea area = chart.ChartAreas[0];
            area.AxisX.Title = "σ (Real)";
            area.AxisY.Title = "jω (Imag)";

            area.AxisX.Minimum = -10;
            area.AxisX.Maximum = 2;
            area.AxisY.Minimum = -10;
            area.AxisY.Maximum = 10;
            area.AxisX.Interval = 2;
            area.AxisY.Interval = 2;

            area.AxisX.Crossing = 0;
            area.AxisY.Crossing = 0;

            area.AxisX.StripLines.Clear();

            double xMin = area.AxisX.Minimum;
            double xMax = area.AxisX.Maximum;

            StripLine stableStrip = new StripLine();
            stableStrip.IntervalOffset = xMin;
            stableStrip.StripWidth = Math.Abs(0.0 - xMin);
            stableStrip.BackColor = Color.FromArgb(50, Color.LightGreen);
            stableStrip.Text = "Stable";
            stableStrip.TextAlignment = StringAlignment.Near;
            stableStrip.TextLineAlignment = StringAlignment.Far;

            StripLine unstableStrip = new StripLine();
            unstableStrip.IntervalOffset = 0.0;
            unstableStrip.StripWidth = xMax - 0.0;
            unstableStrip.BackColor = Color.FromArgb(50, Color.LightCoral);
            unstableStrip.Text = "Unstable";
            unstableStrip.TextAlignment = StringAlignment.Far;
            unstableStrip.TextLineAlignment = StringAlignment.Far;

            area.AxisX.StripLines.Add(stableStrip);
            area.AxisX.StripLines.Add(unstableStrip);

            double sp = -1.0 / tauEff;

            if (sp < xMin) sp = xMin + 0.1;
            if (sp > xMax) sp = xMax - 0.1;

            Series sPole = new Series();
            sPole.ChartType = SeriesChartType.Point;
            sPole.MarkerStyle = MarkerStyle.Cross;
            sPole.MarkerSize = 12;
            sPole.Color = Color.Black;
            sPole.LegendText = "Pole";
            sPole.Points.AddXY(sp, 0.0);
            chart.Series.Add(sPole);

            chart.Legends.Clear();
            chart.Legends.Add(new Legend());

            chart.Titles.Clear();
            chart.Titles.Add(new Title(
                "H(s) = " + Kpv.ToString("F2") + " / (1 + " + tauEff.ToString("F3") +
                "s)   Pole: s = " + (-1.0 / tauEff).ToString("F2"),
                Docking.Top,
                new Font("Arial", 9, FontStyle.Regular),
                Color.Black));
        }

        private void PlotPoleZero(Chart chart, double tauEff)
        {
            chart.Series.Clear();

            ChartArea area = chart.ChartAreas[0];
            area.AxisX.Title = "Re{z}";
            area.AxisY.Title = "Im{z}";

            area.AxisX.Minimum = -1.2;
            area.AxisX.Maximum = 1.2;
            area.AxisY.Minimum = -1.2;
            area.AxisY.Maximum = 1.2;
            area.AxisX.Interval = 0.5;
            area.AxisY.Interval = 0.5;

            area.AxisX.Crossing = 0;
            area.AxisY.Crossing = 0;

            Series sUnitCircle = new Series();
            sUnitCircle.ChartType = SeriesChartType.Line;
            sUnitCircle.BorderWidth = 1;
            sUnitCircle.Color = Color.LightGray;
            sUnitCircle.IsVisibleInLegend = false;
            int circlePoints = 100;
            for (int i = 0; i <= circlePoints; i++)
            {
                double angle = i * 2 * Math.PI / circlePoints;
                sUnitCircle.Points.AddXY(Math.Cos(angle), Math.Sin(angle));
            }
            chart.Series.Add(sUnitCircle);

            double sp = -1.0 / tauEff;
            double Ts = 1.0 / FS_CURR;
            double zp = Math.Exp(sp * Ts);

            Series sPoles = new Series();
            sPoles.ChartType = SeriesChartType.Point;
            sPoles.MarkerStyle = MarkerStyle.Cross;
            sPoles.MarkerSize = 10;
            sPoles.Color = Color.Red;
            sPoles.LegendText = "Pole";
            sPoles.Points.AddXY(zp, 0.0);
            chart.Series.Add(sPoles);

            Series sZeros = new Series();
            sZeros.ChartType = SeriesChartType.Point;
            sZeros.MarkerStyle = MarkerStyle.Circle;
            sZeros.MarkerSize = 8;
            sZeros.Color = Color.Blue;
            sZeros.LegendText = "Zero";
            sZeros.Points.AddXY(0.0, 0.0);
            chart.Series.Add(sZeros);

            chart.Legends.Clear();
            chart.Legends.Add(new Legend());

            chart.Titles.Clear();
            chart.Titles.Add(new Title(
                "Z-Plane: pole = " + zp.ToString("F3") + ", zero = 0",
                Docking.Top,
                new Font("Arial", 9, FontStyle.Regular),
                Color.Black));
        }
    }
}
