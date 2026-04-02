using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using System.Data;
using System;
using System.Text.Json;
using System.IO;
using System.Collections.Generic;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCors(options => { options.AddPolicy("AllowAll", p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()); });
var app = builder.Build();
app.UseCors("AllowAll");

string connectionString = @"Server=.\SQLEXPRESS;Database=OTOPARK SİSTEMİ;Trusted_Connection=True;TrustServerCertificate=True;";


// ==============================================================================
// 3. ARKA PLAN: Benzersiz Takip No Üretme Mimarisi (#ARK-1024 formatında)
// ==============================================================================
string TakipNoUret()
{
    Random rnd = new Random();
    int rastgeleNumara = rnd.Next(1000, 9999);
    string tick = DateTime.Now.ToString("ff"); 
    return $"ARK-{rastgeleNumara}{tick}";
}


// ==============================================================================
// 3. ARKA PLAN: Ücret Hesaplama Algoritması (TimeSpan ile) ve 15 Dk Ücretsiz Kuralı
// ==============================================================================
decimal UcretHesaplamaAlgoritmasi(DateTime giris, DateTime cikis, decimal tarife)
{
    TimeSpan fark = cikis - giris;
    if (fark.TotalMinutes <= 15) return 0; // 15 dakika kuralı
    
    double saat = Math.Ceiling(fark.TotalHours);
    if(saat < 1) saat = 1; 

    return (decimal)saat * tarife;
}


// ==============================================================================
// VATANDAŞ/GİŞE GİRİŞİ: Slot Otomasyonu ve Güvenli Veri Ekimi
// ==============================================================================
app.MapPost("/api/giris", async (HttpRequest req) => 
{
    try 
    {
        var rawBody = await new StreamReader(req.Body).ReadToEndAsync();
        var data = JsonSerializer.Deserialize<JsonElement>(rawBody);
        string plaka = data.GetProperty("plaka").GetString();
        int tipId = data.GetProperty("tipId").GetInt32();
        
        string takipNo = TakipNoUret();
        string durum = "İçeride"; 
        
        using var conn = new SqlConnection(connectionString);
        conn.Open();

        // 1. Arrayda yoksay ekle
        string sql1 = "IF NOT EXISTS (SELECT 1 FROM Araclar WHERE Plaka = @Plaka) BEGIN INSERT INTO Araclar (Plaka, TarifeID) VALUES (@Plaka, @TipId); END";
        using var cmd1 = new SqlCommand(sql1, conn);
        cmd1.Parameters.AddWithValue("@Plaka", plaka);
        cmd1.Parameters.AddWithValue("@TipId", tipId);
        cmd1.ExecuteNonQuery();

        // 2. Giriş Fişini Kes
         string sql = @"
            DECLARE @AracID INT = (SELECT AracID FROM Araclar WHERE Plaka = @Plaka);
            DECLARE @AlanID INT = (SELECT TOP 1 AlanID FROM ParkAlanlari WHERE Durum = 0); -- Rastgele boş alan
            
            IF @AlanID IS NULL SET @AlanID = 1; -- Fallback
            
            INSERT INTO GirisCikisKayitlari (AracID, AlanID, GirisZamani, TakipNo, AracDurumu)
            VALUES (@AracID, @AlanID, GETDATE(), @TakNo, @Durum);
            
            UPDATE ParkAlanlari SET Durum = 1 WHERE AlanID = @AlanID;";

        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@Plaka", plaka);
        cmd.Parameters.AddWithValue("@TakNo", takipNo);
        cmd.Parameters.AddWithValue("@Durum", durum);
        cmd.ExecuteNonQuery();

        return Results.Ok(new { Mesaj = "Giriş Başarılı!", TakipNo = takipNo });
    } 
    catch(Exception ex) { return Results.Problem(ex.Message); }
});


// ==============================================================================
// MÜŞTERİ BİLET/DURUM SORGULAMA
// ==============================================================================
app.MapGet("/api/vatandas/sorgula/{takipNo}", (string takipNo) =>
{
    try
    {
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        string sql = @"
            SELECT G.GirisZamani, F.SaatlikUcret 
            FROM GirisCikisKayitlari G
            JOIN Araclar A ON G.AracID = A.AracID
            JOIN FiyatTarifeleri F ON A.TarifeID = F.TarifeID
            WHERE (G.TakipNo = @TakNo OR A.Plaka = @TakNo) AND G.CikisZamani IS NULL"; 
            
        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@TakNo", takipNo);
        using var reader = cmd.ExecuteReader();
        if(reader.Read()) {
            DateTime giris = reader.GetDateTime(0);
            decimal tarife = reader.GetDecimal(1);
            DateTime cikis = DateTime.Now;
            decimal borc = UcretHesaplamaAlgoritmasi(giris, cikis, tarife);
            return Results.Ok(new { girisSaat = giris.ToString("HH:mm"), borc = borc, durum = "Ödeme Bekliyor" });
        }
        return Results.Problem("Otoparkta böyle bir araç bulunamadı veya çıkış yapmış!");
    }
    catch(Exception ex) { return Results.Problem(ex.Message); }
});


// ==============================================================================
// MÜŞTERİ ÖDEME SİMÜLASYONU VE TAMAMLAMA
// ==============================================================================
app.MapPost("/api/vatandas/ode", async (HttpRequest req) =>
{
    try {
        var rawBody = await new StreamReader(req.Body).ReadToEndAsync();
        var data = JsonSerializer.Deserialize<JsonElement>(rawBody);
        string takipNo = data.GetProperty("takipNo").GetString();
        
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        
        string sql = @"
            DECLARE @Alan INT = (SELECT AlanID FROM GirisCikisKayitlari WHERE (TakipNo = @TakNo OR AracID = (SELECT AracID FROM Araclar WHERE Plaka=@TakNo)) AND CikisZamani IS NULL);
            UPDATE GirisCikisKayitlari SET AracDurumu = 'Tamamlandı', OdemeDurumu = 1, CikisZamani = GETDATE() WHERE (TakipNo = @TakNo OR AracID = (SELECT AracID FROM Araclar WHERE Plaka=@TakNo)) AND CikisZamani IS NULL;
            UPDATE ParkAlanlari SET Durum = 0 WHERE AlanID = @Alan;
        ";
        
        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@TakNo", takipNo);
        cmd.ExecuteNonQuery();

        return Results.Ok(new { Mesaj = "Ödeme Alındı!" });
    } catch(Exception ex) { return Results.Problem(ex.Message); }
});


// ==============================================================================
// PERSONEL VE PERSONEL OTOMASYONU (SQL KALICI KAYIT)
// ==============================================================================
app.MapGet("/api/personel", () => {
    try {
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        using var cmd = new SqlCommand("IF EXISTS (SELECT * FROM sysobjects WHERE name='Personeller') SELECT SicilNo, AdSoyad, Rol, KayitTarihi FROM Personeller ELSE SELECT 1 WHERE 1=0", conn);
        using var reader = cmd.ExecuteReader();
        var list = new List<object>();
        while(reader.Read()) {
            list.Add(new { sicil = reader.GetString(0), ad = reader.GetString(1), rol = reader.GetString(2), tarih = reader.GetDateTime(3).ToString("dd.MM.yyyy") });
        }
        return Results.Ok(list);
    } catch { return Results.Ok(new List<object>()); } 
});

app.MapPost("/api/personel", async (HttpRequest req) => {
    try {
        var rawBody = await new StreamReader(req.Body).ReadToEndAsync();
        var data = JsonSerializer.Deserialize<JsonElement>(rawBody);
        
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        new SqlCommand(@"
            IF NOT EXISTS (SELECT * FROM sysobjects WHERE name='Personeller' and xtype='U')
            CREATE TABLE Personeller (PersonelID INT IDENTITY(1,1) PRIMARY KEY, AdSoyad NVARCHAR(100), Rol NVARCHAR(50), SicilNo NVARCHAR(20), KayitTarihi DATETIME DEFAULT GETDATE());
        ", conn).ExecuteNonQuery();

        string sql = "INSERT INTO Personeller (AdSoyad, Rol, SicilNo) VALUES (@Ad, @Rol, @Sicil)";
        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@Ad", data.GetProperty("ad").GetString());
        cmd.Parameters.AddWithValue("@Rol", data.GetProperty("rol").GetString());
        cmd.Parameters.AddWithValue("@Sicil", "#P-" + new Random().Next(1000,9999).ToString());
        cmd.ExecuteNonQuery();
        return Results.Ok();
    } catch(Exception ex) { return Results.Problem(ex.Message); }
});

app.MapDelete("/api/personel/{sicil}", (string sicil) => {
    try {
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        using var cmd = new SqlCommand("DELETE FROM Personeller WHERE SicilNo=@S", conn);
        cmd.Parameters.AddWithValue("@S", sicil);
        cmd.ExecuteNonQuery();
        return Results.Ok();
    } catch(Exception ex) { return Results.Problem(ex.Message); }
});


// ==============================================================================
// ABONE YÖNETİMİ (SQL KALICI KAYIT)
// ==============================================================================
app.MapPost("/api/abone", async (HttpRequest req) => {
    try {
        var rawBody = await new StreamReader(req.Body).ReadToEndAsync();
        var data = JsonSerializer.Deserialize<JsonElement>(rawBody);
        
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        new SqlCommand(@"
            IF NOT EXISTS (SELECT * FROM sysobjects WHERE name='Aboneler' and xtype='U')
            CREATE TABLE Aboneler (AboneID INT IDENTITY(1,1) PRIMARY KEY, AdSoyad NVARCHAR(100), Plaka NVARCHAR(20), Tel NVARCHAR(20), Tip NVARCHAR(50), SicilNo NVARCHAR(20));
        ", conn).ExecuteNonQuery();

        string sql = "INSERT INTO Aboneler (AdSoyad, Plaka, Tel, Tip, SicilNo) VALUES (@Ad, @Plaka, @Tel, @Tip, @Sicil)";
        using var cmd = new SqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("@Ad", data.GetProperty("ad").GetString());
        cmd.Parameters.AddWithValue("@Plaka", data.GetProperty("plaka").GetString());
        cmd.Parameters.AddWithValue("@Tel", data.GetProperty("tel").GetString());
        cmd.Parameters.AddWithValue("@Tip", data.GetProperty("tip").GetString());
        cmd.Parameters.AddWithValue("@Sicil", "#CST-" + new Random().Next(1000,9999).ToString());
        cmd.ExecuteNonQuery();
        return Results.Ok();
    } catch(Exception ex) { return Results.Problem(ex.Message); }
});

app.MapGet("/api/abone", () => {
    try {
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        using var cmd = new SqlCommand("IF EXISTS (SELECT * FROM sysobjects WHERE name='Aboneler') SELECT SicilNo, AdSoyad, Plaka, Tel, Tip FROM Aboneler ELSE SELECT 1 WHERE 1=0", conn);
        using var reader = cmd.ExecuteReader();
        var list = new List<object>();
        while(reader.Read()) {
            list.Add(new { sicil = reader.GetString(0), ad = reader.GetString(1), plaka = reader.GetString(2), tel = reader.GetString(3), tip = reader.GetString(4) });
        }
        return Results.Ok(list);
    } catch { return Results.Ok(new List<object>()); }
});

app.MapDelete("/api/abone/{sicil}", (string sicil) => {
    try {
        using var conn = new SqlConnection(connectionString);
        conn.Open();
        using var cmd = new SqlCommand("DELETE FROM Aboneler WHERE SicilNo=@S", conn);
        cmd.Parameters.AddWithValue("@S", sicil);
        cmd.ExecuteNonQuery();
        return Results.Ok();
    } catch(Exception ex) { return Results.Problem(ex.Message); }
});


// ==============================================================================
// Dashboard Stats
// ==============================================================================
app.MapGet("/api/stats", () =>
{
    try
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();

        using var cmd1 = new SqlCommand("SELECT COUNT(*) FROM GirisCikisKayitlari WHERE CikisZamani IS NULL", connection);
        int carsInside = (int)cmd1.ExecuteScalar();

        using var cmd2 = new SqlCommand("SELECT COUNT(*) FROM ParkAlanlari WHERE Durum = 0", connection);
        int emptySpots = (int)cmd2.ExecuteScalar();

        using var cmd3 = new SqlCommand("SELECT ISNULL(SUM(ToplamUcret), 0) FROM GirisCikisKayitlari WHERE CAST(GirisZamani AS DATE) = CAST(GETDATE() AS DATE) AND OdemeDurumu = 1", connection);
        decimal todayIncome = (decimal)cmd3.ExecuteScalar();

        return Results.Ok(new { carsInside, emptySpots, todayIncome, totalCapacity = emptySpots + carsInside });
    }
    catch (Exception ex)
    {
        return Results.Problem(ex.Message);
    }
});

app.MapGet("/api/recent", () =>
{
    try
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        
        string query = @"
            SELECT TOP 5 
                A.Plaka, 
                F.AracTipi, 
                G.GirisZamani, 
                P.AlanKodu, 
                G.CikisZamani 
            FROM GirisCikisKayitlari G 
            JOIN Araclar A ON G.AracID = A.AracID 
            JOIN ParkAlanlari P ON G.AlanID = P.AlanID
            JOIN FiyatTarifeleri F ON A.TarifeID = F.TarifeID
            ORDER BY G.GirisZamani DESC";
            
        using var command = new SqlCommand(query, connection);
        using var reader = command.ExecuteReader();
        
        var list = new List<object>();
        while(reader.Read())
        {
            list.Add(new {
                plaka = reader.GetString(0),
                tip = reader.GetString(1),
                giris = reader.GetDateTime(2).ToString("HH:mm"),
                alan = reader.GetString(3),
                durum = reader.IsDBNull(4) ? "İçeride" : "Çıktı"
            });
        }
        return Results.Ok(list);
    }
    catch (Exception ex)
    {
        return Results.Problem(ex.Message);
    }
});

app.Run("http://localhost:5000");
