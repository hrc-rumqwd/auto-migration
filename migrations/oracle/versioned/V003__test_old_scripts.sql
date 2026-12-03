
PROCEDURE PROC_BAOCAO_CHAMSOC_KHUYEN_NGHI_TTV
	(
	    p_from_date            IN DATE,
	    p_to_date              IN DATE,
	    p_idcn_list            IN VARCHAR2,   -- danh sach IDCN cach nhau boi dau phay; NULL = moi chi nhanh
	    p_idchuyenkhoa         IN NUMBER,     -- NULL = ca Nhi va San
	    p_idbskham             IN NUMBER,     -- NULL = khong gioi han theo bac si kham (chi xem luot do bac si nay kham)
	    p_idthungan            IN NUMBER,     -- NULL = khong gioi han theo le tan (chi xem luot le tan nay thu ngan)
	    p_cursor               OUT SYS_REFCURSOR
	)
	IS
	BEGIN
	    OPEN p_cursor FOR
		WITH params AS
		(
			SELECT
				p_from_date AS from_date,
				p_to_date  AS to_date
			FROM dual
		),
		-- phan quyen theo vai tro KPI do ung dung tinh (khong con tai khoan hard-code trong proc)
		cn_scope AS (
			SELECT /*+ MATERIALIZE */
				   TO_NUMBER(REGEXP_SUBSTR(p_idcn_list, '[^,]+', 1, LEVEL)) AS idcn
			FROM dual
			WHERE p_idcn_list IS NOT NULL
			CONNECT BY LEVEL <= REGEXP_COUNT(p_idcn_list, '[^,]+')
		),
		ttc_scope AS (
			SELECT /*+ MATERIALIZE */
				   idbnttc
			FROM system.benhnhanthongtinchung
			WHERE ngaykham >= p_from_date
			  AND ngaykham < p_to_date + 1
			  AND (checkdelete IS NULL OR checkdelete <> 1)
			  AND idchuyenkhoa IN (1,2)
		),
		datas as (
	    select
	        ck.tenchuyenkhoa as nhanh,bn.mabenhnhan
	        ,bn.tenbenhnhan
	        ,bn.IDBN
	        ,trunc(ttc.ngaykham) as ngaykham
	        ,cn.tenchinhanh as chinhanh
	        ,cn.idchinhanh
	        ,ttc.bskham as bacsikham
	        ,ttc.idbskham as IdBacSiKham -- IDBACSIKHAM
	        ,ca.idcalamviec
	        ,ca.tenca as calamviec
	        ,case when bsin.idbnttc is null then 'Ch?a in' else 'D? in' end as trangthaiin
	        ,bsin.thoigianinletan
	        ,bsin.thoigianinbacsi
	        ,bsin.solaninletan
	        ,bsin.solaninbacsi

	        ,bsin.bacsiin
	        ,bsin.letanin
	        ,bsin.idletanin
	        ,bsin.idbacsiin
	        ,bntt.IDTHUNGAN AS idletantiepnhan
	        ,ttc.idbnttc
	        ,ttc.DA_KIEMTRA_RAVE
	        ,ttc.IDCN
	        ,ttc.IDCHUYENKHOA
	        ,ttc.NGUOITAO AS TENLETANTIEPNHAN
	        --,cn.idchinhanh
	        --,ttc.idbn
	        --,case when dnt.ngaytao is not null then 1 else 0 end as codenghithe
	        --,case when bt.ngaythanhtoan is not null then 1 else 0 end as cobanthe
	    from system.benhnhanthongtinchung ttc
	    join system.calamviec ca on ca.idcalamviec=ttc.idcalamviec
	    join system.chuyenkhoa ck on ck.idchuyenkhoa=ttc.idchuyenkhoa
	    join system.chinhanh cn on cn.idchinhanh=ttc.idcn
	 	LEFT JOIN system.BENHNHANTHANHTOAN bntt ON ttc.IDBNTTC = bntt.IDBNTTC
	    left join (

	    	-- old
	--    	select pi.idbnttc
	--            ,max(pi.ngaytao) as thoigianin
	--            ,sum(solanin) as solanin
	--            ,count(case pi.isletan when 1 then 1 end) as letanin
	--            ,count(case when pi.isletan is null or pi.isletan <> 1 then 1 end) as bacsiin
	--
	--            -- l?y id l? tan in
	--            ,MAX(CASE pi.isletan WHEN 1 THEN pi.NGUOITAO END) AS idletanin
	--
	--            -- l?y id bac s? in
	--            , MAX(
	--                CASE
	--                    WHEN pi.isletan IS NULL OR pi.isletan <> 1
	--                    THEN pi.NGUOITAO
	--                END
	--            ) AS idbacsiin
	--
	----			        from system.benhnhanthongtinchung_cskh_phieuin pi where pi.isletan=0
	--        from system.benhnhanthongtinchung_cskh_phieuin pi
	--        group by pi.idbnttc

	    	-- phan bi?t s? l?n in gi?a l? tan va bac s?
			SELECT pi.idbnttc
				,MAX(CASE WHEN pi.isletan = 1 THEN pi.ngaytao END) AS thoigianinletan
				,MAX(CASE WHEN pi.isletan = 0 THEN pi.ngaytao END) AS thoigianinbacsi

				,SUM(CASE WHEN pi.isletan = 1 THEN pi.solanin ELSE 0 END) AS solaninletan
				,SUM(CASE WHEN pi.isletan = 0 THEN pi.solanin ELSE 0 END) AS solaninbacsi

			    ,COUNT(CASE pi.isletan WHEN 1 THEN 1 END) AS letanin
			    ,COUNT(CASE WHEN pi.isletan IS NULL OR pi.isletan <> 1 THEN 1 END) AS bacsiin

			    -- l?y id l? tan in
			    ,MAX(CASE pi.isletan WHEN 1 THEN pi.NGUOITAO END) AS idletanin

			    -- l?y id bac s? in
			    ,MAX(
			        CASE
			            WHEN pi.isletan IS NULL OR pi.isletan <> 1
			            THEN pi.NGUOITAO
			        END
			    ) AS idbacsiin

			FROM system.benhnhanthongtinchung_cskh_phieuin pi
			JOIN ttc_scope s
				ON s.idbnttc = pi.idbnttc
			GROUP BY pi.idbnttc

	    ) bsin on bsin.idbnttc=ttc.idbnttc

	    LEFT JOIN (
			SELECT DISTINCT
				   idcn,
				   idbn,
				   TRUNC(ngaytao) ngaytao
			FROM system.phieudenghi_thethanhvien
			WHERE (checkdelete IS NULL OR checkdelete <> 1)
			  AND phieudenghithethanhviencreatortype = 1
		) dnt
		ON dnt.idcn = ttc.idcn
		AND dnt.idbn = ttc.idbn
		AND ttc.ngaykham >= dnt.ngaytao
		AND ttc.ngaykham <  dnt.ngaytao + 1
	    LEFT JOIN (
			SELECT DISTINCT
				   idchinhanh,
				   idbn,
				   TRUNC(ngaythanhtoan) ngaythanhtoan
			FROM system.thethanhvien_phieuthu
		) bt
		ON bt.idchinhanh = ttc.idcn
		AND bt.idbn = ttc.idbn
		AND ttc.ngaykham >= bt.ngaythanhtoan
		AND ttc.ngaykham <  bt.ngaythanhtoan + 1
	    join system.benhnhan bn on bn.idbn=ttc.idbn
	    LEFT JOIN system.nguoidung nd ON ttc.idbskham = nd.idnv
	    cross join params p
	    where (ttc.checkdelete is null or ttc.checkdelete <> 1)
	    	and ttc.ngaykham >= p.from_date and ttc.ngaykham < p.to_date + 1
			AND bntt.IDLOAITT = 1
		    -- Pham vi du lieu theo vai tro KPI (ung dung truyen vao):
	    --   * chi nhanh: p_idcn_list (QLVH cum, bac si truong); NULL = tat ca
	    --   * chuyen khoa: p_idchuyenkhoa (GD chuyen mon); NULL = ca hai
	    --   * chinh minh: p_idbskham (bac si) va/hoac p_idthungan (le tan); ca hai NULL = khong gioi han theo nguoi
	    AND (p_idcn_list IS NULL OR ttc.idcn IN (SELECT idcn FROM cn_scope))
	    AND (p_idchuyenkhoa IS NULL OR ttc.idchuyenkhoa = p_idchuyenkhoa)
	    AND (
	        (p_idbskham IS NULL AND p_idthungan IS NULL)
	        OR (p_idbskham IS NOT NULL AND ttc.idbskham = p_idbskham)
	        OR (p_idthungan IS NOT NULL AND bntt.idthungan = p_idthungan)
	    )

	    and ttc.bskham is not null
	    and ttc.loaitiemchung is null
	    and ttc.trangthaikhambenh <> 1
	    and ttc.idchuyenkhoa in (1,2)
	)
	select d.*
	    ,COUNT(*) OVER () AS tongluottiepnhan
	    ,COUNT(CASE WHEN bacsiin = 1 THEN 1 END) OVER () AS bacsidain
	from datas d
	order by d.nhanh,d.chinhanh,d.calamviec;


END PROC_BAOCAO_CHAMSOC_KHUYEN_NGHI_TTV;