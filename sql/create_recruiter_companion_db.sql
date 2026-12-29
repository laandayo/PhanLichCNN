-- ============================================================================
-- Phần Mềm Support GPLX — Script tạo CSDL phụ lưu Cán bộ tuyển sinh (CBTS)
-- Mục đích: Tách riêng dữ liệu Cán bộ tuyển sinh để KHÔNG đụng chạm CSDL GPLX chính.
-- An toàn khi chạy lại nhiều lần (Idempotent).
-- ============================================================================

IF DB_ID(N'PhanLich_Support') IS NULL
BEGIN
    CREATE DATABASE [PhanLich_Support];
END
GO

USE [PhanLich_Support];
GO

IF OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.HocVien_CanBoTuyenSinh
    (
        Id                INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_HocVien_CanBoTuyenSinh PRIMARY KEY,
        MaKH              NVARCHAR(50)  NOT NULL,
        SoCCCD            NVARCHAR(32)  NOT NULL CONSTRAINT DF_HV_CBTS_SoCCCD DEFAULT (N''),
        HoVaTen           NVARCHAR(150) NOT NULL CONSTRAINT DF_HV_CBTS_HoVaTen DEFAULT (N''),
        HoVaTenKhongDau   NVARCHAR(150) NOT NULL CONSTRAINT DF_HV_CBTS_HoVaTenKD DEFAULT (N''),
        NamSinh           INT           NULL,
        CanBoTuyenSinh    NVARCHAR(150) NOT NULL,
        NguonNhap         NVARCHAR(50)  NOT NULL CONSTRAINT DF_HV_CBTS_NguonNhap DEFAULT (N'Excel'),
        UpdatedAt         DATETIME2(0)  NOT NULL CONSTRAINT DF_HV_CBTS_UpdatedAt DEFAULT (SYSDATETIME())
    );
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_HV_CBTS_MaKH_SoCCCD' AND object_id = OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh')
)
BEGIN
    CREATE INDEX IX_HV_CBTS_MaKH_SoCCCD
        ON dbo.HocVien_CanBoTuyenSinh (MaKH, SoCCCD);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_HV_CBTS_SoCCCD' AND object_id = OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh')
)
BEGIN
    CREATE INDEX IX_HV_CBTS_SoCCCD
        ON dbo.HocVien_CanBoTuyenSinh (SoCCCD);
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = N'IX_HV_CBTS_MaKH_NameYear' AND object_id = OBJECT_ID(N'dbo.HocVien_CanBoTuyenSinh')
)
BEGIN
    CREATE INDEX IX_HV_CBTS_MaKH_NameYear
        ON dbo.HocVien_CanBoTuyenSinh (MaKH, HoVaTenKhongDau, NamSinh);
END
GO
