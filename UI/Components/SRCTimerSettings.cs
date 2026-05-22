using System;
using System.Xml;
using System.Windows.Forms;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LiveSplit.UI.Components
{
	public partial class SRCTimerSettings : UserControl
	{
		public LayoutMode Mode { get; set; }

		private string UploadKeyFile = "Livesplit.SRCTimer/uploadkey.txt";
		private string PasswordFile = "Livesplit.SRCTimer/password.txt";

		private string UploadKeyFolder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

		public string UploadKey { get { return GetUploadKey(); } }
		public string Password { get { return GetPassword(); } }

		public string Path { get; set; }

		public SRCTimerSettings()
		{
			InitializeComponent();

			Path = "";
		}

		public void SetSettings(XmlNode node)
		{
			var element = (XmlElement)node;

			Version version = SettingsHelper.ParseVersion(element["Version"]);
			Path = SettingsHelper.ParseString(element["Path"]);

			txtPath.Text = GetUploadKey();
			txtPassword.Text = GetPassword();
		}

		private string GetUploadKey()
		{
			if (!string.IsNullOrEmpty(this.Path))
			{
				string key = this.Path;
				SaveUploadKey(key);
				return key;
			}

			if (!string.IsNullOrEmpty(txtPath.Text))
			{
				return txtPath.Text;
			}

			string filePath = System.IO.Path.Combine(UploadKeyFolder, UploadKeyFile);

			if (!File.Exists(filePath))
				return "";

			return File.ReadAllText(filePath).Trim();
		}

		private void SaveUploadKey(string key)
		{
			string filePath = System.IO.Path.Combine(UploadKeyFolder, UploadKeyFile);

			Directory.CreateDirectory(System.IO.Path.GetDirectoryName(filePath));

			File.WriteAllText(filePath, key);

			this.Path = "";
		}

		private string GetPassword()
		{
			if (!string.IsNullOrEmpty(txtPassword.Text))
			{
				return txtPassword.Text;
			}

			string filePath = System.IO.Path.Combine(UploadKeyFolder, PasswordFile);

			if (!File.Exists(filePath))
				return "";

			try
			{
				byte[] encrypted = File.ReadAllBytes(filePath);

				byte[] decrypted = ProtectedData.Unprotect(
					encrypted,
					null,
					DataProtectionScope.CurrentUser);

				return Encoding.UTF8.GetString(decrypted);
			}
			catch
			{
				return "";
			}
		}

		private void SavePassword(string password)
		{
			string filePath = System.IO.Path.Combine(UploadKeyFolder, PasswordFile);

			Directory.CreateDirectory(System.IO.Path.GetDirectoryName(filePath));

			byte[] encrypted = ProtectedData.Protect(
				Encoding.UTF8.GetBytes(password),
				null,
				DataProtectionScope.CurrentUser);

			File.WriteAllBytes(filePath, encrypted);
		}

		public XmlNode GetSettings(XmlDocument document)
		{
			var parent = document.CreateElement("Settings");

			CreateSettingsNode(document, parent);

			return parent;
		}

		public int GetSettingsHashCode()
		{
			return CreateSettingsNode(null, null);
		}

		private int CreateSettingsNode(XmlDocument document, XmlElement parent)
		{
			return SettingsHelper.CreateSetting(document, parent, "Version", "1.1.0");
		}

		private void txtPath_TextChanged(object sender, EventArgs e)
		{
		}

		private void label1_Click(object sender, EventArgs e)
		{
		}

		private void txtPath_Leave(object sender, EventArgs e)
		{
			SaveUploadKey(txtPath.Text);
		}

		private void txtPassword_Leave(object sender, EventArgs e)
		{
			SavePassword(txtPassword.Text);
		}
	}
}
