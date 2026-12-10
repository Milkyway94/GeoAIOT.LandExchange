-- Lớp giả thay PostGIS, CHỈ dùng khi kiểm thử lược đồ ở môi trường không có PostGIS.
-- TUYỆT ĐỐI KHÔNG nạp file này vào môi trường thật: nó định nghĩa geometry là text,
-- nên mọi phép tính không gian sẽ cho kết quả vô nghĩa thay vì báo lỗi.
-- Xem specs/kiem-thu-rang-buoc.md để biết cách dùng.

CREATE SCHEMA IF NOT EXISTS shim;
CREATE DOMAIN geometry AS text;
CREATE FUNCTION geometry(text, int) RETURNS geometry LANGUAGE sql IMMUTABLE AS $$ SELECT $1::geometry $$;
CREATE FUNCTION ST_IsValid(geometry) RETURNS boolean LANGUAGE sql IMMUTABLE AS $$ SELECT true $$;
CREATE FUNCTION ST_Area(geometry) RETURNS double precision LANGUAGE sql IMMUTABLE AS $$ SELECT 1.0::double precision $$;
CREATE FUNCTION ST_Intersects(geometry, geometry) RETURNS boolean LANGUAGE sql IMMUTABLE AS $$ SELECT false $$;
CREATE FUNCTION ST_Transform(geometry, int) RETURNS geometry LANGUAGE sql IMMUTABLE AS $$ SELECT $1 $$;
CREATE FUNCTION ST_Centroid(geometry) RETURNS geometry LANGUAGE sql IMMUTABLE AS $$ SELECT $1 $$;
