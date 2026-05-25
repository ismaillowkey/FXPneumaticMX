using System;
using System.Configuration;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Windows.Input; // Tambahan untuk Mouse Events (Momentary Button)

// Namespace MX Component v5 64-bit
using ActUtlType64Lib;

namespace FXPneumatic
{
    public partial class MainWindow : Window
    {
        // Instansiasi object interop 64-bit MX Component v5
        private ActUtlType64 _plc = new ActUtlType64();
        private DispatcherTimer _timerLoop;
        private bool isConnected = false;
        private bool A_IsMaju, B_IsMaju, C_IsMaju;

        // Flags Interlock: Menjaga state loop agar tidak spamming/tabrakan pas silinder bergerak
        private bool _aMoving = false;
        private bool _bMoving = false;
        private bool _cMoving = false;

        public MainWindow()
        {
            InitializeComponent();
            LoadAppSettings();
            SetupTimer();

            // =========================================================================
            // SETUP EVENT & KONDISI AWAL EXTRA BUTTONS (M0, M1, M2, M3)
            // =========================================================================
            SetExtraButtonsEnabled(false); // Disable semua tombol ekstra kalau belum konek

            // Tombol Toggle A (M0)
            TglBtn_A.Click += (s, e) => {
                if (isConnected) WriteTagMx("M0", TglBtn_A.IsChecked == true ? 1 : 0);
                TglBtn_A.Content = TglBtn_A.IsChecked == true ? "ON" : "OFF";
            };

            // Tombol Momentary B (M1)
            BtnMom_B.PreviewMouseLeftButtonDown += (s, e) => { if (isConnected) WriteTagMx("M1", 1); };
            BtnMom_B.PreviewMouseLeftButtonUp += (s, e) => { if (isConnected) WriteTagMx("M1", 0); };
            BtnMom_B.MouseLeave += (s, e) => { if (isConnected) WriteTagMx("M1", 0); }; // Anti nyangkut

            // Tombol Momentary C (M2)
            BtnMom_C.PreviewMouseLeftButtonDown += (s, e) => { if (isConnected) WriteTagMx("M2", 1); };
            BtnMom_C.PreviewMouseLeftButtonUp += (s, e) => { if (isConnected) WriteTagMx("M2", 0); };
            BtnMom_C.MouseLeave += (s, e) => { if (isConnected) WriteTagMx("M2", 0); }; // Anti nyangkut

            // Tombol Emergency D (M3) -> Default True
            TglBtn_Emergency.Click += (s, e) => {
                if (isConnected) WriteTagMx("M3", TglBtn_Emergency.IsChecked == true ? 1 : 0);
                TglBtn_Emergency.Content = TglBtn_Emergency.IsChecked == true ? "EMG ON" : "EMG TRIPPED";
            };
        }

        private void SetupTimer()
        {
            _timerLoop = new DispatcherTimer();
            _timerLoop.Interval = TimeSpan.FromMilliseconds(100);
            _timerLoop.Tick += TimerLoop_Tick;
        }

        private void LoadAppSettings()
        {
            try
            {
                foreach (string key in ConfigurationManager.AppSettings.AllKeys)
                {
                    if (key == "LogicalStation") { TxtLogicalStation.Text = ConfigurationManager.AppSettings[key]; continue; }
                    if (key == "FxServerPort") { TxtFxPort.Text = ConfigurationManager.AppSettings[key]; continue; }

                    TextBox tb = this.FindName("Txt_" + key) as TextBox;
                    if (tb != null) tb.Text = ConfigurationManager.AppSettings[key];
                }
            }
            catch (Exception ex) { MessageBox.Show("Gagal load config: " + ex.Message); }
        }

        private void InputTextBox_LostFocus(object sender, RoutedEventArgs e)
        {
            TextBox tb = sender as TextBox;
            if (tb != null)
            {
                string key = tb.Name.Replace("Txt_", "");
                UpdateConfig(key, tb.Text);
            }
        }

        private void UpdateConfig(string key, string value)
        {
            try
            {
                // Buka config file
                Configuration config = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.None);

                // Cek apakah key sudah ada, kalau ada update, kalau belum tambah
                if (config.AppSettings.Settings[key] == null)
                    config.AppSettings.Settings.Add(key, value);
                else
                    config.AppSettings.Settings[key].Value = value;

                // Force save agar tertulis ke disk
                config.Save(ConfigurationSaveMode.Modified);

                // Refresh section agar runtime bisa baca nilai terbaru tanpa restart
                ConfigurationManager.RefreshSection("appSettings");
            }
            catch (Exception ex)
            {
                Console.WriteLine("Gagal simpan config: " + ex.Message);
            }
        }

        // Event handler toggle Top Most UI
        private void ChkTopmost_Checked(object sender, RoutedEventArgs e) { this.Topmost = true; }
        private void ChkTopmost_Unchecked(object sender, RoutedEventArgs e) { this.Topmost = false; }

        // =========================================================================
        // MX COMPONENT V5 READ / WRITE
        // =========================================================================
        private void WriteTagMx(string deviceAddress, int value)
        {
            if (!isConnected || string.IsNullOrEmpty(deviceAddress)) return;
            try
            {
                _plc.SetDevice(deviceAddress, value);
            }
            catch (Exception ex) { Console.WriteLine("Write Error: " + ex.Message); }
        }

        // =========================================================================
        // PERIODIC TIMER LOOP (MONITORING PLC TO UI ANIMATION & REALTIME SENSOR)
        // =========================================================================
        private async void TimerLoop_Tick(object sender, EventArgs e)
        {
            if (!isConnected) return;

            try
            {
                // =========================================================================
                // --- KONTROL OTOMATIS & SENSOR REFRESH CYLINDER A ---
                // =========================================================================
                if (!_aMoving)
                {
                    int y1Status = 0;
                    int y2Status = 0;

                    if (!string.IsNullOrEmpty(Txt_A_Y1.Text)) _plc.GetDevice(Txt_A_Y1.Text, out y1Status);
                    if (!string.IsNullOrEmpty(Txt_A_Y2.Text)) _plc.GetDevice(Txt_A_Y2.Text, out y2Status);

                    SolenoidLeft_Y1.Fill = new SolidColorBrush(y1Status == 1 ? Colors.Yellow : Colors.Gray);
                    SolenoidLeft_Y2.Fill = new SolidColorBrush(y2Status == 1 ? Colors.Yellow : Colors.Gray);

                    if (y1Status == 1 && y2Status == 1)
                    {
                        // Bentrok Solenoid (Diam di tempat)
                    }
                    else if (y1Status == 1 && !A_IsMaju)
                    {
                        A_IsMaju = true;
                        _aMoving = true;
                        await JalankanSilinder(RodLeft, SensorLeftMin, SensorLeftMid, SensorLeftMax, SolenoidLeft_Y1, SolenoidLeft_Y2, true, BtnA_Plus, Txt_A_Y1.Text, Txt_A_Y2.Text, Txt_A_1s1.Text, Txt_A_1sMid.Text, Txt_A_1s2.Text);
                        _aMoving = false;
                    }
                    else if (y2Status == 1 && A_IsMaju)
                    {
                        A_IsMaju = false;
                        _aMoving = true;
                        await JalankanSilinder(RodLeft, SensorLeftMin, SensorLeftMid, SensorLeftMax, SolenoidLeft_Y1, SolenoidLeft_Y2, false, BtnA_Minus, Txt_A_Y1.Text, Txt_A_Y2.Text, Txt_A_1s1.Text, Txt_A_1sMid.Text, Txt_A_1s2.Text);
                        _aMoving = false;
                    }

                    if (!_aMoving)
                    {
                        WriteTagMx(Txt_A_1s1.Text, A_IsMaju ? 0 : 1);
                        WriteTagMx(Txt_A_1sMid.Text, 0);
                        WriteTagMx(Txt_A_1s2.Text, A_IsMaju ? 1 : 0);

                        SensorLeftMin.Fill = new SolidColorBrush(A_IsMaju ? Colors.Red : Colors.LimeGreen);
                        SensorLeftMid.Fill = new SolidColorBrush(Colors.Red);
                        SensorLeftMax.Fill = new SolidColorBrush(A_IsMaju ? Colors.LimeGreen : Colors.Red);
                    }
                }

                // =========================================================================
                // --- KONTROL OTOMATIS & SENSOR REFRESH CYLINDER B ---
                // =========================================================================
                if (!_bMoving)
                {
                    int y1Status = 0;
                    int y2Status = 0;

                    if (!string.IsNullOrEmpty(Txt_B_Y1.Text)) _plc.GetDevice(Txt_B_Y1.Text, out y1Status);
                    if (!string.IsNullOrEmpty(Txt_B_Y2.Text)) _plc.GetDevice(Txt_B_Y2.Text, out y2Status);

                    SolenoidCenter_Y1.Fill = new SolidColorBrush(y1Status == 1 ? Colors.Yellow : Colors.Gray);
                    SolenoidCenter_Y2.Fill = new SolidColorBrush(y2Status == 1 ? Colors.Yellow : Colors.Gray);

                    if (y1Status == 1 && y2Status == 1)
                    {
                        // Bentrok Solenoid
                    }
                    else if (y1Status == 1 && !B_IsMaju)
                    {
                        B_IsMaju = true;
                        _bMoving = true;
                        await JalankanSilinder(RodCenter, SensorCenterMin, SensorCenterMid, SensorCenterMax, SolenoidCenter_Y1, SolenoidCenter_Y2, true, BtnB_Plus, Txt_B_Y1.Text, Txt_B_Y2.Text, Txt_B_2s1.Text, Txt_B_2sMid.Text, Txt_B_2s2.Text);
                        _bMoving = false;
                    }
                    else if (y2Status == 1 && B_IsMaju)
                    {
                        B_IsMaju = false;
                        _bMoving = true;
                        await JalankanSilinder(RodCenter, SensorCenterMin, SensorCenterMid, SensorCenterMax, SolenoidCenter_Y1, SolenoidCenter_Y2, false, BtnB_Minus, Txt_B_Y1.Text, Txt_B_Y2.Text, Txt_B_2s1.Text, Txt_B_2sMid.Text, Txt_B_2s2.Text);
                        _bMoving = false;
                    }

                    if (!_bMoving)
                    {
                        WriteTagMx(Txt_B_2s1.Text, B_IsMaju ? 0 : 1);
                        WriteTagMx(Txt_B_2sMid.Text, 0);
                        WriteTagMx(Txt_B_2s2.Text, B_IsMaju ? 1 : 0);

                        SensorCenterMin.Fill = new SolidColorBrush(B_IsMaju ? Colors.Red : Colors.LimeGreen);
                        SensorCenterMid.Fill = new SolidColorBrush(Colors.Red);
                        SensorCenterMax.Fill = new SolidColorBrush(B_IsMaju ? Colors.LimeGreen : Colors.Red);
                    }
                }

                // =========================================================================
                // --- KONTROL OTOMATIS & SENSOR REFRESH CYLINDER C ---
                // =========================================================================
                if (!_cMoving)
                {
                    int y1Status = 0;
                    int y2Status = 0;

                    if (!string.IsNullOrEmpty(Txt_C_Y1.Text)) _plc.GetDevice(Txt_C_Y1.Text, out y1Status);
                    if (!string.IsNullOrEmpty(Txt_C_Y2.Text)) _plc.GetDevice(Txt_C_Y2.Text, out y2Status);

                    SolenoidRight_Y1.Fill = new SolidColorBrush(y1Status == 1 ? Colors.Yellow : Colors.Gray);
                    SolenoidRight_Y2.Fill = new SolidColorBrush(y2Status == 1 ? Colors.Yellow : Colors.Gray);

                    if (y1Status == 1 && y2Status == 1)
                    {
                        // Bentrok Solenoid
                    }
                    else if (y1Status == 1 && !C_IsMaju)
                    {
                        C_IsMaju = true;
                        _cMoving = true;
                        await JalankanSilinder(RodRight, SensorRightMin, SensorRightMid, SensorRightMax, SolenoidRight_Y1, SolenoidRight_Y2, true, BtnC_Plus, Txt_C_Y1.Text, Txt_C_Y2.Text, Txt_C_3s1.Text, Txt_C_3sMid.Text, Txt_C_3s2.Text);
                        _cMoving = false;
                    }
                    else if (y2Status == 1 && C_IsMaju)
                    {
                        C_IsMaju = false;
                        _cMoving = true;
                        await JalankanSilinder(RodRight, SensorRightMin, SensorRightMid, SensorRightMax, SolenoidRight_Y1, SolenoidRight_Y2, false, BtnC_Minus, Txt_C_Y1.Text, Txt_C_Y2.Text, Txt_C_3s1.Text, Txt_C_3sMid.Text, Txt_C_3s2.Text);
                        _cMoving = false;
                    }

                    if (!_cMoving)
                    {
                        WriteTagMx(Txt_C_3s1.Text, C_IsMaju ? 0 : 1);
                        WriteTagMx(Txt_C_3sMid.Text, 0);
                        WriteTagMx(Txt_C_3s2.Text, C_IsMaju ? 1 : 0);

                        SensorRightMin.Fill = new SolidColorBrush(C_IsMaju ? Colors.Red : Colors.LimeGreen);
                        SensorRightMid.Fill = new SolidColorBrush(Colors.Red);
                        SensorRightMax.Fill = new SolidColorBrush(C_IsMaju ? Colors.LimeGreen : Colors.Red);
                    }
                }
            }
            catch (Exception ex) { Console.WriteLine("Loop Error: " + ex.Message); }
        }

        // =========================================================================
        // CORE LOGIC ANIMASI CYLINDER & FEEDBACK SENSOR KE PLC
        // =========================================================================
        private async Task JalankanSilinder(Rectangle rod, Ellipse sMin, Ellipse sMid, Ellipse sMax,
                                            Ellipse solY1, Ellipse solY2, bool isMaju, Button btn,
                                            string deviceY1, string deviceY2,
                                            string addrMin, string addrMid, string addrMax)
        {
            sMin.Fill = sMid.Fill = sMax.Fill = new SolidColorBrush(Colors.Red);
            WriteTagMx(addrMin, 0);
            WriteTagMx(addrMid, 0);
            WriteTagMx(addrMax, 0);

            solY1.Fill = new SolidColorBrush(isMaju ? Colors.Yellow : Colors.Gray);
            solY2.Fill = new SolidColorBrush(isMaju ? Colors.Gray : Colors.Yellow);

            DoubleAnimation rodAnim = new DoubleAnimation { From = rod.Width, To = isMaju ? 100 : 20, Duration = TimeSpan.FromMilliseconds(700) };
            rod.BeginAnimation(FrameworkElement.WidthProperty, rodAnim);

            await Task.Delay(350);
            sMid.Fill = new SolidColorBrush(Colors.LimeGreen);
            WriteTagMx(addrMid, 1);

            await Task.Delay(350);
            sMid.Fill = new SolidColorBrush(Colors.Red);
            WriteTagMx(addrMid, 0);

            if (isMaju)
            {
                sMax.Fill = new SolidColorBrush(Colors.LimeGreen);
                WriteTagMx(addrMax, 1);
            }
            else
            {
                sMin.Fill = new SolidColorBrush(Colors.LimeGreen);
                WriteTagMx(addrMin, 1);
            }
        }

        // =========================================================================
        // CONNECTION MANAGEMENT (MX COMPONENT V5 WITH SAFETY HOMING ON DISCONNECT)
        // =========================================================================
        private async void ConnectMx_Click(object sender, RoutedEventArgs e)
        {
            if (isConnected)
            {
                // DISCONNECT: Cuma putus koneksi, jangan paksa homing
                BtnConnectMx.IsEnabled = false;
                BtnConnectMx.Content = "Disconnecting...";

                _timerLoop.Stop();

                // Putus koneksi resmi
                _plc.Close();

                isConnected = false;
                BtnConnectMx.Content = "Connect to MX Component";
                BtnConnectMx.Background = Brushes.LightGreen;
                BtnConnectMx.IsEnabled = true;

                TxtLogicalStation.IsEnabled = TxtFxPort.IsEnabled = true;

                // Tombol manual TETAP AKTIF biar bisa dimaenin pas offline
                SetManualButtonsEnabled(true);
                SetExtraButtonsEnabled(false);
                return;
            }

            if (string.IsNullOrEmpty(TxtLogicalStation.Text))
            {
                MessageBox.Show("Isi Logical Station Number terlebih dahulu!");
                return;
            }

            try
            {
                BtnConnectMx.Content = "Connecting..."; BtnConnectMx.IsEnabled = false;

                _plc.ActLogicalStationNumber = int.Parse(TxtLogicalStation.Text);
                int returnCode = _plc.Open();

                if (returnCode == 0)
                {
                    UpdateConfig("LogicalStation", TxtLogicalStation.Text);
                    UpdateConfig("FxServerPort", TxtFxPort.Text);

                    isConnected = true;
                    BtnConnectMx.Content = "Disconnect";
                    BtnConnectMx.Background = Brushes.Salmon;
                    TxtLogicalStation.IsEnabled = TxtFxPort.IsEnabled = false;

                    // Tombol manual TETAP AKTIF saat konek (interlock di logic animasi yg ngatur)
                    SetManualButtonsEnabled(true);
                    SetExtraButtonsEnabled(true);

                    // Cukup sinkron status M0/M3 tanpa paksa gerak silinder
                    WriteTagMx("M0", TglBtn_A.IsChecked == true ? 1 : 0);
                    WriteTagMx("M3", TglBtn_Emergency.IsChecked == true ? 1 : 0);

                    _timerLoop.Start();
                    MessageBox.Show("Koneksi Berhasil!");
                }
                else
                {
                    BtnConnectMx.Content = "Connect to MX Component";
                    MessageBox.Show($"Gagal Konek! Error Code: 0x{returnCode:X8}");
                }
            }
            catch (Exception ex)
            {
                BtnConnectMx.Content = "Connect to MX Component";
                MessageBox.Show("Error Exception: " + ex.Message);
            }
            finally { BtnConnectMx.IsEnabled = true; }
        }
        private void SetManualButtonsEnabled(bool enabled)
        {
            BtnA_Plus.IsEnabled = enabled; BtnA_Minus.IsEnabled = enabled;
            BtnB_Plus.IsEnabled = enabled; BtnB_Minus.IsEnabled = enabled;
            BtnC_Plus.IsEnabled = enabled; BtnC_Minus.IsEnabled = enabled;
        }

        private void SetExtraButtonsEnabled(bool enabled)
        {
            TglBtn_A.IsEnabled = enabled;
            BtnMom_B.IsEnabled = enabled;
            BtnMom_C.IsEnabled = enabled;
            TglBtn_Emergency.IsEnabled = enabled;
        }

        // =========================================================================
        // VALIDATION & OFFLINE MANUAL BUTTON HANDLERS
        // =========================================================================
        private void InputTextBox_TextChanged(object sender, TextChangedEventArgs e) { }

        private void NumberValidationTextBox(object sender, System.Windows.Input.TextCompositionEventArgs e)
        {
            Regex regex = new Regex("[^0-9]+");
            e.Handled = regex.IsMatch(e.Text);
        }

        private async void BtnA_Plus_Click(object sender, RoutedEventArgs e) { if (A_IsMaju || _aMoving) return; A_IsMaju = true; _aMoving = true; await JalankanSilinder(RodLeft, SensorLeftMin, SensorLeftMid, SensorLeftMax, SolenoidLeft_Y1, SolenoidLeft_Y2, true, BtnA_Plus, Txt_A_Y1.Text, Txt_A_Y2.Text, Txt_A_1s1.Text, Txt_A_1sMid.Text, Txt_A_1s2.Text); _aMoving = false; }
        private async void BtnA_Minus_Click(object sender, RoutedEventArgs e) { if (!A_IsMaju || _aMoving) return; A_IsMaju = false; _aMoving = true; await JalankanSilinder(RodLeft, SensorLeftMin, SensorLeftMid, SensorLeftMax, SolenoidLeft_Y1, SolenoidLeft_Y2, false, BtnA_Minus, Txt_A_Y1.Text, Txt_A_Y2.Text, Txt_A_1s1.Text, Txt_A_1sMid.Text, Txt_A_1s2.Text); _aMoving = false; }
        private async void BtnB_Plus_Click(object sender, RoutedEventArgs e) { if (B_IsMaju || _bMoving) return; B_IsMaju = true; _bMoving = true; await JalankanSilinder(RodCenter, SensorCenterMin, SensorCenterMid, SensorCenterMax, SolenoidCenter_Y1, SolenoidCenter_Y2, true, BtnB_Plus, Txt_B_Y1.Text, Txt_B_Y2.Text, Txt_B_2s1.Text, Txt_B_2sMid.Text, Txt_B_2s2.Text); _bMoving = false; }
        private async void BtnB_Minus_Click(object sender, RoutedEventArgs e) { if (!B_IsMaju || _bMoving) return; B_IsMaju = false; _bMoving = true; await JalankanSilinder(RodCenter, SensorCenterMin, SensorCenterMid, SensorCenterMax, SolenoidCenter_Y1, SolenoidCenter_Y2, false, BtnB_Minus, Txt_B_Y1.Text, Txt_B_Y2.Text, Txt_B_2s1.Text, Txt_B_2sMid.Text, Txt_B_2s2.Text); _bMoving = false; }
        private async void BtnC_Plus_Click(object sender, RoutedEventArgs e) { if (C_IsMaju || _cMoving) return; C_IsMaju = true; _cMoving = true; await JalankanSilinder(RodRight, SensorRightMin, SensorRightMid, SensorRightMax, SolenoidRight_Y1, SolenoidRight_Y2, true, BtnC_Plus, Txt_C_Y1.Text, Txt_C_Y2.Text, Txt_C_3s1.Text, Txt_C_3sMid.Text, Txt_C_3s2.Text); _cMoving = false; }
        private async void BtnC_Minus_Click(object sender, RoutedEventArgs e) { if (!C_IsMaju || _cMoving) return; C_IsMaju = false; _cMoving = true; await JalankanSilinder(RodRight, SensorRightMin, SensorRightMid, SensorRightMax, SolenoidRight_Y1, SolenoidRight_Y2, false, BtnC_Minus, Txt_C_Y1.Text, Txt_C_Y2.Text, Txt_C_3s1.Text, Txt_C_3sMid.Text, Txt_C_3s2.Text); _cMoving = false; }
    }
}