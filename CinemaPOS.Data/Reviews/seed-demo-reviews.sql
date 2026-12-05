-- Dữ liệu cho danh mục 20 phim trong CinemaDb demo. Chạy bằng sqlcmd với -f 65001.
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;

DECLARE @Reviews table (Title nvarchar(200), Reviewer int, Rating int CHECK (Rating BETWEEN 1 AND 5),
    Content nvarchar(2000), PRIMARY KEY (Title, Reviewer));

INSERT @Reviews (Title, Reviewer, Rating, Content) VALUES
-- Phim được đánh giá cao
(N'Hành Tinh Bắp Rang', 1, 5, N'Cảnh Luna lái tàu sát sông bơ trong lúc mặt đất nổ lách tách vừa hồi hộp vừa buồn cười. Bé nhà mình ra rạp vẫn bắt chước tiếng B-09 đếm ngược.'),
(N'Hành Tinh Bắp Rang', 2, 5, N'Cái hay là các núi ngô và dòng bơ tham gia hẳn vào cuộc giải cứu. Nhìn từng cụm hạt nổ lan qua sườn núi là hiểu nguy hiểm đang đến, chẳng cần ai đứng giải thích.'),
(N'Hành Tinh Bắp Rang', 3, 4, N'Vua Bắp cố giữ vẻ uy nghi trong lúc chiếc vương miện bơ méo dần là miếng hài mình thích nhất. Mấy câu đùa Max ham ăn ở đầu phim lặp hơi nhiều.'),
(N'Biệt Đội Ngân Hà', 1, 5, N'Đoạn đội Atlas băng qua vùng xác tàu rất đáng xem bản 3D. Các mảnh kim loại cho thấy hướng chuyển động, nên mình vẫn theo được ai đang che cho ai dù cảnh rất nhanh.'),
(N'Biệt Đội Ngân Hà', 2, 4, N'Luna và Atlas tranh luận qua bộ đàm nghe như hai người có cách chỉ huy khác nhau thật. Phần giữa nói nhiều về nguồn năng lượng, giá mà dành thêm thời gian cho quan hệ của cả đội.'),
(N'Biệt Đội Ngân Hà', 3, 4, N'Tiếng động cơ tắt khi máy quay chuyển ra ngoài thân tàu làm mình nín thở. B-01 chen mấy câu đúng lúc, riêng Blaze hơi bị đóng khung vào vai chọc cười.'),
(N'Mùa Hè Ở Phố Cổ', 1, 5, N'Cảnh cả nhà kê ghế nhựa ra hiên nhìn mưa giữ máy lâu vừa đủ để nghe tiếng nước từ mái tôn xuống. Không cần lời giải thích vẫn thấy hai thế hệ đang dè dặt làm hòa.'),
(N'Mùa Hè Ở Phố Cổ', 2, 5, N'Thích cách phim quay một con ngõ hai lần, buổi sáng đầy tiếng rao và tới trưa chỉ còn tiếng quạt. Nhịp sống đổi theo giờ khiến phố cổ có người ở, có hàng xóm để nhớ.'),
(N'Mùa Hè Ở Phố Cổ', 3, 4, N'Đoạn dọn quầy cuối buổi bằng vài câu nói cụt ngủn mà nghe ra hết tình cảm của người nhà. Có điều tuyến nhóm bạn thời thơ ấu xuất hiện ít, mình muốn thấy họ gắn với con phố thế nào.'),
(N'Tiệm Ảnh Cuối Hẻm', 1, 5, N'Lúc hai chị em đưa dải âm bản lên sát đèn để tìm dấu hiệu nhận ra chủ ảnh, phim cho khán giả dò cùng. Sự háo hức ấy làm cảnh đóng gói máy ảnh của cha về sau buồn hơn hẳn.'),
(N'Tiệm Ảnh Cuối Hẻm', 2, 5, N'Mỗi người tới nhận ảnh nhớ một chi tiết khác với thứ nằm giữa khung hình. Nhờ vậy tiệm ảnh có cả lịch sử của xóm, còn hai chị em được thấy công việc của cha qua mắt người khác.'),
(N'Tiệm Ảnh Cuối Hẻm', 3, 4, N'Chị muốn giao cuộn phim cho đúng người, em chỉ muốn đóng cửa cho xong. Cuộc cãi nhau trong phòng tráng rất đời, dù lượt đi tìm địa chỉ thứ hai có thể cắt bớt.'),
(N'Hồ Sơ Căn Gác Số Bảy', 1, 5, N'Hai bản vẽ chỉ lệch vị trí một cửa sổ mà làm mình phải nhớ lại cầu thang đầu phim. Manh mối nằm ngay trong khung hình, xem lần hai vẫn có cái để tìm.'),
(N'Hồ Sơ Căn Gác Số Bảy', 2, 4, N'Tiếng bước chân ngắt quãng trên cầu thang tập thể tạo căng thẳng tự nhiên. Đoạn nhân viên lưu trữ đối chiếu số nhà thú vị hơn đoạn cuối đem hồ sơ ra đọc lại.'),
(N'Hồ Sơ Căn Gác Số Bảy', 3, 5, N'Chi tiết số nhà mới được sơn đè lên biển cũ khiến việc đổi địa chỉ thành đầu mối có trọng lượng. Mình thích một phim trinh thám để người xem tự nối các chi tiết như vậy.'),
(N'Bếp Nhỏ Ngày Mưa', 1, 5, N'Cảnh ba người nếm cùng một nồi canh rồi mỗi người đề nghị thêm một thứ nói rất rõ họ nhớ bà theo ba cách khác nhau. Món canh có vai trò hẳn hoi trong câu chuyện.'),
(N'Bếp Nhỏ Ngày Mưa', 2, 4, N'Tiếng dao thớt của buổi bán đầu tiên làm căn bếp sống lại, nhất là lúc người trẻ nhất chưa quen nhịp chuyền bát. Vài hồi tưởng về bà có thể ngắn hơn để giữ cái duyên của cảnh hiện tại.'),
(N'Thành Phố Dưới Mặt Hồ', 1, 5, N'Phim cắt từ nét bút trong sổ tay của cha sang đường mái nhà hiện dần khi nước rút rất đẹp. Mình hiểu cô thợ lặn nhận ra điều gì ngay trước khi cô cất lời.'),
(N'Thành Phố Dưới Mặt Hồ', 2, 4, N'Các cảnh dưới nước dùng tiếng thở và ánh đèn pin rất tiết chế, khiến mỗi lần thấy một chi tiết quen trong bản vẽ đều có sức nặng. Đoạn giải thích lịch sử khu phố ở giữa hơi dày.'),
(N'Bầy Diều Qua Thung Lũng', 1, 5, N'Cảnh ông dạy cháu thử độ căng của dây bằng đầu ngón tay khiến lần thả diều qua sườn núi có sức nặng. Mình hồi hộp vì đã thấy hai ông cháu vá từng nan tre từ trước.'),
(N'Bầy Diều Qua Thung Lũng', 2, 4, N'Tiếng gió và bóng diều chạy qua mặt ruộng rất đáng xem trên màn ảnh rộng. Mình chỉ tiếc chuyện vì sao làng bỏ lễ hội cũ được nhắc quá nhanh.'),

-- Phim có ý kiến trái chiều hoặc ở mức trung bình
(N'Cuộc Đua Cuối Cùng', 1, 4, N'Thích đoạn xe vào cua trên đường ướt, góc máy thấp cho thấy bánh sau bắt đầu trượt trước khi tay lái sửa hướng. Xem IMAX đáng tiền dù tuyến đối thủ hơi mỏng.'),
(N'Cuộc Đua Cuối Cùng', 2, 3, N'Phim làm mình nghe rõ sự khác nhau giữa tiếng máy khi lên và xuống số. Đáng tiếc chuyện chọn lốp và chiến thuật pit chỉ lướt qua, nên diễn biến trên đường đua dễ đoán.'),
(N'Cuộc Đua Cuối Cùng', 3, 2, N'Đến vòng quyết định, phim cắt liên tục qua vô lăng, chân ga rồi khán đài. Mình mất dấu hai xe đang cách nhau bao xa, thành ra cuộc bám đuổi bớt hồi hộp.'),
(N'Chuyến Xe Qua Đèo Mây', 1, 4, N'Màn chuyền hành lý dọc xe để dồn chỗ cho người say đèo có nhịp hài tự nhiên. Chỉ một việc vụn mà biết ngay ai biết lo, ai giỏi ra lệnh, ai toàn nói rồi đứng nhìn.'),
(N'Chuyến Xe Qua Đèo Mây', 2, 2, N'Xe cứ dừng, hành khách cãi tài xế, rồi lại lên đường mà quan hệ giữa họ gần như đứng yên. Cảnh đường đèo đẹp nhưng đến lần dừng thứ ba mình đã hết tò mò.'),
(N'Người Gác Đèn Cuối Đảo', 1, 3, N'Ánh đèn quét qua mưa và tiếng sóng đập vào chân tháp dựng được sức ép của đêm bão. Song phim dành quá nhiều thoại để nhắc hai chị em còn cách tàu bao xa.'),
(N'Người Gác Đèn Cuối Đảo', 2, 3, N'Lúc hai chị em phải nghe tín hiệu giữa tiếng gió, mình thực sự lo cho con tàu. Những đoạn nhắc lại bất hòa cũ của họ sau đó chen vào hơi lâu, làm nhịp cứu hộ chùng xuống.'),
(N'Quán Mì Mở Lúc Nửa Đêm', 1, 4, N'Hay nhất là đoạn một khách cứ đảo đũa trong tô mì mà chưa dám kể hết chuyện. Anh đầu bếp biết lúc nào để yên cho khách, khiến mấy cảnh ở quầy rất có tình.'),
(N'Quán Mì Mở Lúc Nửa Đêm', 2, 3, N'Thích tiếng nồi nước dùng sôi và nhịp khách đến từng người sau khuya. Đến khi các bí mật phải nối lại, phim giải quyết hơi gọn, giống vài mẩu chuyện hay đặt cạnh nhau.'),

-- Phim bị đánh giá thấp
(N'Đêm Không Ngủ', 1, 2, N'Những lần đèn hành lang tắt đều đi với đúng một kiểu nhạc dồn, nên qua hai cảnh mình đã đoán được lúc nào phim sẽ hù. Mở đầu còn gợi tò mò, nửa sau thì khó thấy sợ.'),
(N'Đêm Không Ngủ', 2, 1, N'Nhân vật nghe tiếng động sau cửa rồi lao vào gần như lần nào cũng vậy. Phim chẳng cho thấy họ rút kinh nghiệm gì sau lần trước, thành ra mình thấy kịch bản đang ép họ gặp rắc rối.'),
(N'Đêm Không Ngủ', 3, 2, N'Phần hay nhất là những phút chỉ nghe tiếng giày trên nền gạch. Về sau nhạc nền phủ cả tiếng chân lẫn khoảng im lặng, biến một đêm có thể rất rợn thành chuỗi cảnh giật mình.'),
(N'Tần Số Sao Băng', 1, 1, N'Phim lập ra quy luật tín hiệu chỉ xuất hiện trước mưa sao băng, nhưng tới lúc cần đẩy truyện lại xử lý nó như máy có thể bắt sóng bất kỳ lúc nào. Cả bí ẩn mất sức nặng từ đó.'),
(N'Tần Số Sao Băng', 2, 2, N'Cảnh kỹ sư xoay núm dò giữa tiếng rè có không khí. Sau đó phim dùng liền mấy cuộc gọi để giải nghĩa bản ghi, làm mình chẳng còn được tự nghe hay suy luận cùng nhân vật.'),
(N'Tần Số Sao Băng', 3, 2, N'Bối cảnh đảo khiến mình mong thấy việc mất liên lạc ảnh hưởng đến người trên đảo. Phim phần lớn giữ kỹ sư một mình trước màn hình, nên dù bầu trời đẹp mình vẫn thấy các quyết định khá vô thưởng vô phạt.'),
(N'Mùa Gió Trên Sân Thượng', 1, 2, N'Phim bỏ qua phần ba bạn tập sai nhịp rồi sửa cho nhau, cắt thẳng từ tranh cãi sang một bản phối hoàn chỉnh. Buổi biểu diễn vì thế thiếu cảm giác họ thực sự kiếm được nó.'),
(N'Mùa Gió Trên Sân Thượng', 2, 2, N'Thích tiếng gió chen vào buổi tập đầu trên sân thượng, nhưng về sau bài nào cũng được trộn sạch và giống nhau. Mình muốn nghe cả tiếng amp rè hoặc một lần vào nhầm phách.'),
(N'Mùa Gió Trên Sân Thượng', 3, 1, N'Mùa mưa được nhắc như hạn chót, nhưng hai lần trời nổi gió đều trôi qua mà cả nhóm chẳng phải đổi lịch hay tìm chỗ tập. Áp lực của buổi diễn chỉ nằm trong lời thoại.'),
(N'Bản Nhạc Bên Kia Cầu', 1, 2, N'Việc tìm tác giả bản nhạc cứ lặp lại nhịp tới bến, hỏi một người rồi được chỉ sang chỗ khác. Mấy nốt nhạc lạ đáng lẽ là đầu mối hay lại ít được dàn nhạc đem ra thử.'),
(N'Bản Nhạc Bên Kia Cầu', 2, 1, N'Phim giới thiệu nhân vật chính là thợ sửa đàn nhưng hầu như không để cô dùng nghề đó để lần ra người viết. Tới đoạn dàn học sinh tập bản nhạc, mình vẫn chưa thấy vì sao câu chuyện phải theo chân cô.'),
(N'Mật Mã Rừng Sương', 1, 2, N'Những dấu khắc trên cây lên hình rõ, nhưng phim chỉ cho chúng đủ nghĩa sau khi kiểm lâm đọc lời giải. Mình thấy giống chờ nhân vật báo đáp án hơn là lần theo mật mã.'),
(N'Mật Mã Rừng Sương', 2, 1, N'Trạm mất liên lạc nghe rất nguy cấp, vậy mà giữa phim có ba đoạn đi trong sương với cùng một nhịp nhạc, không thêm gì về đường đi hay tình trạng của trạm. Sự căng thẳng tan hết.'),
(N'Mật Mã Rừng Sương', 3, 2, N'Ánh đèn xuyên sương đẹp, nhưng các cảnh nối từ hàng cây này sang hàng cây khác làm mình không nhận ra kiểm lâm đang men về trạm hay đi vòng. Lạc hướng cùng nhân vật thì hay, mất phương hướng do cách dựng thì mệt.'),
(N'Đường Đua Đom Đóm', 1, 2, N'Cảnh đom đóm bay sát mặt hồ đẹp, còn luật cuộc đua đổi liên tục mỗi khi nhân vật chính bị bỏ xa. Mấy lần về đích chặng nhỏ vì thế không tạo được hồi hộp.'),
(N'Đường Đua Đom Đóm', 2, 1, N'Chú đom đóm nói mình sợ bóng tối, nhưng phim dùng đi dùng lại trò đèn chớp để gây cười rồi cho chú vượt qua quá nhanh. Trẻ con nhà mình còn hỏi từ lúc nào chú hết sợ.'),
(N'Trạm Cuối Mùa Tuyết', 1, 2, N'Mở đầu ray tàu biến mất dưới tuyết rất có sức nặng. Sau đó phim cứ quay lại phòng chờ để nhắc mọi người phải về nhà, trong khi cho quá ít cảnh hai chị em thực sự tìm cách đưa họ đi.'),
(N'Trạm Cuối Mùa Tuyết', 2, 2, N'Mình nhớ hình ảnh găng tay ướt hong bên lò sưởi hơn các hành khách, vì họ được giới thiệu vội rồi biến thành một đám đông. Chuyện ai phải về gấp vì lý do gì đáng lẽ phải rõ hơn.'),
(N'Bảy Phút Trước Bình Minh', 1, 2, N'Đồng hồ trong phòng thu đặt ra hạn chót rất hay, nhưng phim cắt sang các góc cầu quá nhiều khi nhân vật còn đang xác thực cuộc gọi. Mình bị mất dấu còn bao nhiêu thời gian trước khi lên sóng.'),
(N'Bảy Phút Trước Bình Minh', 2, 1, N'Mình chờ phát thanh viên đối chiếu lời người gọi với nguồn trực ban hoặc thông tin giao thông. Kịch bản để anh nghi ngờ rất lâu rồi đưa ra xác nhận quá dễ, nên cuộc chạy đua bảy phút chẳng còn đáng tin.'),

-- Đợt 2
(N'Hành Tinh Bắp Rang', 4, 5, N'Đoạn cả nhóm phải thuyết phục Vua Bắp đưa cư dân đi sơ tán rất vui. Nhà vua cứ sửa lời thông báo cho đúng nghi thức, còn ngoài cửa sổ cả quảng trường đã bắt đầu nổ lốp bốp.'),
(N'Hành Tinh Bắp Rang', 5, 4, N'Mình thích lúc Max đưa phần đồ ăn dành dụm cho mấy cư dân nhỏ. Một cử chỉ đúng với anh chàng ham ăn ấy hơn cả đoạn nhạc cảm động đi kèm.'),
(N'Hành Tinh Bắp Rang', 6, 5, N'Các cư dân bắp rang được tạo hình rõ đến mức bé nhà mình nhận ra ai là ai trong cảnh chạy qua chợ. Chi tiết vài người ôm cả đồ đạc trên quầy làm cuộc tháo chạy vừa vui vừa có đời sống.'),
(N'Biệt Đội Ngân Hà', 4, 5, N'Mình nhớ đoạn cả đội phải chia lượng oxy còn lại. Atlas ngừng nói đúng một nhịp trước khi phân công, đủ để thấy quyết định đó khó với anh đến đâu.'),
(N'Biệt Đội Ngân Hà', 5, 4, N'Màu giáp xanh, tím và đỏ giúp mình nhận ra từng người ngay cả lúc họ qua hành lang mất điện. Có vài cú máy rung trong trận đánh làm mình mỏi mắt khi xem 3D.'),
(N'Biệt Đội Ngân Hà', 6, 4, N'B-01 báo số liệu liền một mạch rồi khựng lại khi đường truyền nhiễu, nghe rất ra tính cách. Mình muốn bộ phim để Blaze giải quyết thêm một tình huống bằng đầu óc thay vì cứ tung lửa.'),
(N'Mùa Hè Ở Phố Cổ', 4, 5, N'Đoạn hai người chuyền từng bát nước qua cửa sổ hẹp chỉ nghe tiếng đồ sành chạm nhau. Mình thích cách họ làm chung được một việc nhỏ trước khi đủ bình tĩnh nói chuyện.'),
(N'Mùa Hè Ở Phố Cổ', 5, 4, N'Ánh nắng trong căn gác thay đổi theo lúc mở từng cánh chớp, nhìn ra được cái oi của một chiều hè. Vài cảnh hồi tưởng phủ màu vàng hơi đậm, trong khi các cảnh hiện tại đã đủ gợi nhớ.'),
(N'Mùa Hè Ở Phố Cổ', 6, 5, N'Cảnh đi trả chiếc ghế mượn cuối ngõ làm mình bật cười vì bà hàng xóm vừa càm ràm vừa dúi thêm đồ ăn. Phim bắt đúng cái thân mà vẫn hay nói móc của người ở cạnh nhau lâu năm.'),
(N'Tiệm Ảnh Cuối Hẻm', 4, 4, N'Những bàn tay lật ảnh trên quầy được quay đủ gần để thấy người nào sợ làm quăn mép, người nào chỉ liếc rồi đặt xuống. Mình tiếc đoạn hai chị em nhắc lại ý đó thành lời.'),
(N'Tiệm Ảnh Cuối Hẻm', 5, 5, N'Cách người em lau ống kính theo đúng thói quen của cha dù đang sốt ruột khóa cửa làm mình nhớ mãi. Phim để tình cảm hiện ra trong động tác quen tay.'),
(N'Tiệm Ảnh Cuối Hẻm', 6, 5, N'Khi tấm ảnh đầu tiên hiện hình trong khay thuốc, cả hai chị em chỉ đứng nhìn. Bộ phim cho mình đủ thời gian nhìn gương mặt trong ảnh và hiểu vì sao họ quyết định tìm tiếp.'),
(N'Hồ Sơ Căn Gác Số Bảy', 4, 5, N'Lúc nhân viên lưu trữ lần theo vết đinh cũ trên thanh tay vịn, máy quay cho mình thấy nó ngang tầm mắt của nhân vật. Thích kiểu suy luận bắt đầu từ một thứ rất tầm thường như vậy.'),
(N'Hồ Sơ Căn Gác Số Bảy', 5, 4, N'Bà hàng xóm nhớ chỗ sinh hoạt của từng nhà theo tên người ở chứ chẳng nhớ số cửa. Cách hỏi chuyện đó làm khu tập thể có sức sống, dù đoạn tra sổ ở ngay sau hơi dài.'),
(N'Hồ Sơ Căn Gác Số Bảy', 6, 5, N'Trên cùng một hành lang, góc quay từ hai đầu làm mình để ý các cánh cửa mở ngược chiều. Xem lại mới thấy phim đã chuẩn bị rất kỹ cho những suy luận về căn gác.'),
(N'Bếp Nhỏ Ngày Mưa', 4, 5, N'Đến giờ bán mà cơm chưa chín, người mẹ vừa xin khách chờ vừa chia việc cho cả nhà. Mình thấy rõ vì sao quán cũ sống được nhờ sự tháo vát hơn là nhờ một công thức gia truyền.'),
(N'Bếp Nhỏ Ngày Mưa', 5, 4, N'Cảnh chắt vá nước đầu nồi canh để nếm lại rất chân thật, nhất là lúc người cháu phát hiện mình cho rau quá sớm. Giá mà phim dành thêm một đoạn cho những người khách từng ăn cơm của bà.'),
(N'Thành Phố Dưới Mặt Hồ', 4, 5, N'Khi mặt hồ thấp đi, các bậc đá lộ từng nấc và kích thước khu phố dần hiện ra. Cách hé lộ bằng địa hình làm cú chuyển từ câu chuyện gia đình sang chuyện cả cộng đồng rất tự nhiên.'),
(N'Thành Phố Dưới Mặt Hồ', 5, 4, N'Có cảnh cô thợ lặn áp trang sổ lên kính để so một đường gân trên mặt tiền; nét bút run lên theo tay cô làm mình chú ý đến ký ức của người cha. Nhạc ở đoạn đó vào hơi sớm.'),
(N'Bầy Diều Qua Thung Lũng', 4, 4, N'Mấy đứa nhỏ thử chạy ngược hướng gió để kéo diều lên, vấp một lượt rồi mới hiểu ông đang chỉ gì. Cảnh hậu trường lễ hội sinh động hơn phần phát biểu khai mạc.'),
(N'Bầy Diều Qua Thung Lũng', 5, 5, N'Mình thích chiếc diều của ông cháu được vá bằng mảnh giấy khác màu. Khi cả làng thả diều, vẫn nhận ra của hai người từ xa và nhớ công họ đã bỏ ra để sửa nó.'),
(N'Cuộc Đua Cuối Cùng', 4, 5, N'Đoạn kỹ thuật viên nghe bộ đàm rồi ra hiệu cho tay đua chờ đúng một vòng mới vào pit là chỗ mình thích nhất. Lần hiếm hoi phim để người trong gara góp phần thắng thua rõ ràng.'),
(N'Cuộc Đua Cuối Cùng', 5, 2, N'Khúc hai xe đổi vị trí sau lúc phất cờ vàng cần một góc rộng để theo dõi. Phim chỉ cho thấy phản ứng trong buồng lái, nên mình phải dựa vào bình luận viên mới biết ai vừa vượt.'),
(N'Cuộc Đua Cuối Cùng', 6, 3, N'Tiếng bộ đàm méo vì động cơ làm cảnh lái xe khá thật, nhưng mấy câu động viên trước chặng đua lặp ý từ cảnh ở gara. Mình hứng thú với phần đường đua hơn chuyện ngoài đường đua.'),
(N'Chuyến Xe Qua Đèo Mây', 4, 4, N'Đoạn người bán hàng dùng các túi đồ trên xe để giữ một chỗ ngồi khỏi lắc làm mình cười. Người ít nói nhất chuyến lại là người biết xoay xở nhất, một chi tiết làm nhóm hành khách dễ mến hơn.'),
(N'Chuyến Xe Qua Đèo Mây', 5, 2, N'Vừa tới điểm sạt lở, những người ban đầu nhất định đòi quay xe đổi ý gần như cùng lúc. Sự hợp tác đáng lẽ là điểm thú vị nhất lại đến quá dễ để mình tin.'),
(N'Người Gác Đèn Cuối Đảo', 4, 4, N'Hai chị em chọn lúc sóng rút mới trèo qua chân tháp, phim cho nghe từng đợt sóng trước khi họ bước. Đó là đoạn thấy họ lớn lên ở đảo và hiểu mặt biển.'),
(N'Người Gác Đèn Cuối Đảo', 5, 2, N'Mình muốn thấy con tàu phản ứng ra sao mỗi khi tín hiệu đổi, nhưng gần hết phim máy quay giữ ở bờ. Câu chuyện cứu hộ thiếu một nửa góc nhìn nên dễ hụt cảm xúc.'),
(N'Quán Mì Mở Lúc Nửa Đêm', 4, 3, N'Việc đầu bếp nhớ ai ăn mì mềm, ai gọi thêm hành tạo cảm giác đây là quán quen. Đến đoạn anh phải giữ kín chuyện cho nhiều khách cùng lúc, phim giải quyết qua vài câu nói quá gọn.'),
(N'Quán Mì Mở Lúc Nửa Đêm', 5, 2, N'Bộ phim mở ra nhiều chuyện nhỏ bằng những chiếc ghế trống ở quầy, rồi quay lại dồn giải thích trong một đêm. Mình thích nhịp sinh hoạt đầu phim hơn phần kết nối các bí mật.'),
(N'Đêm Không Ngủ', 4, 1, N'Phần mở đầu cố để mình thuộc đường ra khỏi tầng, nhưng tới cảnh chạy thoát lại đổi góc đến mức không nhận ra cầu thang ở đâu. Mất dấu đường đi thì cũng mất luôn lý do phải căng thẳng.'),
(N'Đêm Không Ngủ', 5, 2, N'Cuộc gọi giữa hai nhân vật đáng ra có sức nặng vì một người đang cố giữ giọng bình tĩnh. Phim chèn tiếng động lớn vào cả lúc họ im lặng, làm chìm mất phần diễn hay nhất.'),
(N'Đêm Không Ngủ', 6, 2, N'Một nhân vật kể rằng đã thức trắng mấy đêm, nhưng nét mặt và phản xạ từ đầu tới cuối vẫn y hệt. Mình không cảm được sự mệt mỏi mà nhan đề hứa hẹn.'),
(N'Tần Số Sao Băng', 4, 2, N'Giàn ăng-ten trên đảo lên hình ấn tượng, nhưng lần nhân vật thử sửa nó lại được cắt như một đoạn nhạc minh họa. Mình không hiểu anh thử sai ở đâu hay vì sao lần sau thu được tín hiệu.'),
(N'Tần Số Sao Băng', 5, 1, N'Ban đầu bản ghi rè đến mức nhân vật phải lọc từng nhịp. Về sau lại có một bản nghe rõ đúng lúc kịch bản cần giải thích, khiến công việc dò sóng trước đó thành thừa.'),
(N'Tần Số Sao Băng', 6, 2, N'Khoảnh khắc ánh sao quét qua mặt biển đẹp, nhưng âm thanh lạ trong sóng vô tuyến gần như không thay đổi giữa các lần xuất hiện. Mình mong mỗi bản ghi sẽ đẩy bí ẩn đi thêm một bước.'),
(N'Mùa Gió Trên Sân Thượng', 4, 2, N'Mỗi bạn có một gu nhạc riêng lúc mới gặp, nhưng tới buổi ráp bài phim cho cả ba đồng ý ngay sau một câu nói. Mình muốn nghe họ thử hai cách đánh cùng một đoạn điệp khúc.'),
(N'Mùa Gió Trên Sân Thượng', 5, 1, N'Phim cho một bạn bỏ tập vì việc ở nhà, rồi đưa bạn ấy trở lại mà bỏ luôn cuộc nói chuyện với gia đình. Đây là mâu thuẫn mình thấy thật nhất nên hụt khi bị gác lại.'),
(N'Mùa Gió Trên Sân Thượng', 6, 2, N'Thích cảnh hàng xóm nghe thử ban nhạc từ dưới sân, nhưng phim chỉ dùng họ để vỗ tay hay than ồn. Sân thượng chung cư có thể tạo ra nhiều chuyện hơn thế.'),
(N'Bản Nhạc Bên Kia Cầu', 4, 2, N'Một chỗ tẩy xóa trên bản nhạc gợi ra bản phối cũ, vậy mà nhóm học sinh bỏ qua nó suốt một quãng dài. Câu chuyện mất một cơ hội để dùng âm nhạc làm manh mối.'),
(N'Bản Nhạc Bên Kia Cầu', 5, 1, N'Những cảnh qua phà đều dùng cùng giai điệu và góc quay, kể cả lúc tâm trạng của cô thợ đàn đã khác. Đến chuyến phà thứ ba mình có cảm giác đang xem lại một đoạn chuyển cảnh.'),
(N'Mật Mã Rừng Sương', 4, 2, N'Đoạn kiểm lâm thử liên lạc bằng máy dự phòng cho thấy anh biết nghề. Tiếc là cảnh sau không theo tiếp tín hiệu đó mà đổi thẳng sang một loạt dấu khắc mới.'),
(N'Mật Mã Rừng Sương', 5, 2, N'Phim dành nhiều cận cảnh cho vết khắc ướt nhưng hiếm khi cho thấy vị trí của chúng trên đường đi. Mình khó phân biệt đâu là ký hiệu lặp, đâu là dấu mới đáng lưu ý.'),
(N'Mật Mã Rừng Sương', 6, 1, N'Càng gần trạm thì sương càng dày, nhưng tiếng chim và tiếng cành gãy được trộn giống hệt đoạn đầu. Không gian đáng ra phải đổi theo đường đi lại nghe như một đoạn âm thanh lặp.'),
(N'Đường Đua Đom Đóm', 4, 2, N'Phim giới thiệu từng đối thủ bằng ánh sáng khác nhau, nhưng trong chặng bay quan trọng lại cắt quá nhanh để nhận ra họ. Mình gần như chỉ biết ai hơn ai lúc nhân vật hô kết quả.'),
(N'Đường Đua Đom Đóm', 5, 1, N'Xóm ven hồ cần ánh sáng là động lực tốt, nhưng phim chẳng cho thấy cuộc sống ở xóm thay đổi ra sao khi đèn yếu đi. Mục tiêu của chú đom đóm vì thế thiếu sức nặng.'),
(N'Trạm Cuối Mùa Tuyết', 4, 2, N'Tấm bảng giờ tàu bị tuyết che mất phần cuối là một hình ảnh hay, nhưng sự cố đường ray chỉ được thông báo qua loa. Mình muốn thấy hai chị em thử phương án khác rồi thực sự vấp khó khăn.'),
(N'Trạm Cuối Mùa Tuyết', 5, 1, N'Trong phòng chờ có người không liên lạc được với nhà, một lý do đủ để sốt ruột. Phim bỏ dở tình tiết đó, rồi lại để nhân vật ấy đứng yên suốt đoạn tranh luận dài về chuyện về nhà.'),
(N'Bảy Phút Trước Bình Minh', 4, 2, N'Phim dùng đèn báo lên sóng để đếm ngược, nhưng ngay cao trào lại cắt sang hồi tưởng. Khi quay về phòng thu mình mất cảm giác đang chạy đua với đồng hồ.'),
(N'Bảy Phút Trước Bình Minh', 5, 1, N'Phần hậu trường bản tin hứa hẹn xung đột giữa đưa tin sớm và kiểm chứng. Phim để mọi người trong ê-kíp đồng ý quá nhanh, làm quyết định khó nhất trở thành thủ tục.');

-- Đợt 3: 50 đánh giá mỗi phim, với phân bố sao riêng cho từng tựa.
DECLARE @Profiles table (Id int PRIMARY KEY, Title nvarchar(200) UNIQUE,
    FiveStars int, FourStars int, ThreeStars int, TwoStars int);
INSERT @Profiles VALUES
    (1, N'Hành Tinh Bắp Rang', 44, 6, 0, 0),
    (2, N'Hồ Sơ Căn Gác Số Bảy', 40, 8, 2, 0),
    (3, N'Tiệm Ảnh Cuối Hẻm', 35, 11, 4, 0),
    (4, N'Mùa Hè Ở Phố Cổ', 32, 12, 6, 0),
    (5, N'Bếp Nhỏ Ngày Mưa', 28, 14, 8, 0),
    (6, N'Thành Phố Dưới Mặt Hồ', 24, 17, 9, 0),
    (7, N'Bầy Diều Qua Thung Lũng', 19, 19, 12, 0),
    (8, N'Biệt Đội Ngân Hà', 16, 19, 15, 0),
    (9, N'Cuộc Đua Cuối Cùng', 10, 16, 20, 3),
    (10, N'Quán Mì Mở Lúc Nửa Đêm', 6, 13, 22, 7),
    (11, N'Chuyến Xe Qua Đèo Mây', 4, 9, 20, 15),
    (12, N'Người Gác Đèn Cuối Đảo', 2, 6, 15, 26),
    (13, N'Trạm Cuối Mùa Tuyết', 0, 0, 14, 33),
    (14, N'Mùa Gió Trên Sân Thượng', 0, 0, 10, 34),
    (15, N'Mật Mã Rừng Sương', 0, 0, 7, 34),
    (16, N'Đêm Không Ngủ', 0, 0, 5, 31),
    (17, N'Tần Số Sao Băng', 0, 0, 3, 28),
    (18, N'Đường Đua Đom Đóm', 0, 0, 2, 22),
    (19, N'Bản Nhạc Bên Kia Cầu', 0, 0, 1, 17),
    (20, N'Bảy Phút Trước Bình Minh', 0, 0, 0, 8);

DECLARE @Notes table (ProfileId int, NoteNo int, Content nvarchar(700), PRIMARY KEY (ProfileId, NoteNo));
INSERT @Notes VALUES
    (1, 1, N'Max nhìn xuống vệt bơ trên ủng trước khi nhận ra dòng chảy đang đổi hướng, một cú chuyển từ hài sang hiểm nguy rất gọn.'),
    (1, 2, N'Cách người dân gõ vỏ nồi gọi nhau rời chợ cho thấy cả hành tinh cùng tham gia cuộc sơ tán.'),
    (1, 3, N'Tiếng nổ lẻ ở sườn núi rút dần thành một chuỗi liên tiếp, nghe ra ngay ngôi sao đã đến gần hơn.'),
    (1, 4, N'B-09 hạ thấp người khi lướt qua đường hầm, ánh mắt LED quét trần làm đoạn đường trông chật đến nghẹt thở.'),
    (1, 5, N'Mũ phi hành gia phản chiếu từng hạt ngô văng trên cao, một nét nhỏ làm cảnh chạy khỏi thung lũng nổi bật trên màn ảnh.'),
    (1, 6, N'Luna đưa Max sang một nhánh sông bơ khác bằng hai dấu tay, đủ thấy họ đã quen phối hợp với nhau từ trước.'),
    (1, 7, N'Một nhóm cư dân tháo mái quầy làm cáng, chi tiết thoáng qua mà nói được nhiều về cách họ đối phó với tai nạn.'),
    (1, 8, N'Đội làm âm thanh phân biệt tiếng bơ sủi, tiếng hạt bung và tiếng động cơ rất rõ ngay ở đoạn đông nhất.'),
    (1, 9, N'Max đang nói đùa thì kéo một cư dân nhỏ sát lại phía mình, diễn biến tự nhiên hơn hẳn một câu thoại khoe lòng tốt.'),
    (1, 10, N'Cảnh toàn bộ thung lũng bừng sáng sau khi hàng ngô đầu tiên nổ lên đáng xem ở rạp nhờ chiều sâu và chuyển động.'),
    (2, 1, N'Đoạn đặt hai bản vẽ dưới cùng một bóng đèn làm những nét sửa bằng tay nhìn rõ hơn, dù lời dẫn sau đó hơi cặn kẽ.'),
    (2, 2, N'Biển số nhà được quay ở ba độ cao khác nhau để người xem hiểu vì sao cùng một địa chỉ có thể được nhớ theo ba cách.'),
    (2, 3, N'Cầu thang tập thể có tiếng vọng khác khi cửa tầng trên mở, một gợi ý thính giác kín đáo trước lúc máy quay đi lên.'),
    (2, 4, N'Tờ phiếu mượn hồ sơ bị nhàu ở một góc trở thành chi tiết đáng nhớ vì phim dành đúng một cận cảnh để ta nhìn kịp.'),
    (2, 5, N'Nhân viên lưu trữ thay vì tin ngay vào mũi tên trên giấy tự bước đo hành lang, làm quá trình kiểm chứng có sức thuyết phục.'),
    (2, 6, N'Cảnh phỏng vấn diễn ra ngay giữa đường đi chợ nên người hàng xóm chỉ kể điều bà nhớ rồi quay sang xách túi, tự nhiên như đời thật.'),
    (2, 7, N'Một khung cửa bị tủ gỗ che nửa chiều ngang làm nghi vấn về số phòng hiện lên bằng hình ảnh trước khi có lời giải.'),
    (2, 8, N'Ống nước chạy lệch trục giữa hai tầng là loại đầu mối xem thoáng qua tưởng vô nghĩa, xem kỹ mới thấy được đặt ngay ngắn từ đầu.'),
    (2, 9, N'Phần dựng giữ cùng hướng di chuyển trước và sau khi mở bản đồ, nên chuyện phức tạp về vị trí căn gác vẫn theo được.'),
    (2, 10, N'Khi nhân vật ngừng tay trước con dấu cũ, không khí trong phòng đọc đột ngột căng lên dù cảnh không hề thêm nhạc.'),
    (3, 1, N'Tiếng máy cuốn phim trong căn phòng đã dọn gần hết đồ nghe rất lạc lõng, đủ gợi chuyện tiệm sắp phải đóng cửa.'),
    (3, 2, N'Cảnh người em xoay tấm ảnh để tìm biển hiệu ở góc trái cho người xem một mục tiêu cụ thể trong cuộc tìm chủ nhân.'),
    (3, 3, N'Hai chị em gói máy ảnh bằng giấy báo có những động tác trái ngược, một người chăm chút còn một người muốn xong thật nhanh.'),
    (3, 4, N'Màu đỏ trong phòng tráng không bị làm quá đậm, vẫn thấy nét mặt khi một người bắt đầu nhớ ra bức ảnh từng được chụp ở đâu.'),
    (3, 5, N'Người chị nhìn lại dòng địa chỉ viết bằng bút chì sau khi hàng xóm chỉ sang ngõ bên, chi tiết nhỏ cho thấy nghề cha để lại cần kiên nhẫn.'),
    (3, 6, N'Cảnh một người nhận ảnh vuốt phẳng góc gập trước khi nhìn mặt người trong ảnh cảm động hơn lời kể về ký ức.'),
    (3, 7, N'Mấy phong bì đựng phim được ghi bằng những nét chữ khác nhau khiến hành trình qua từng nhà có cảm giác thật.'),
    (3, 8, N'Việc người em dừng lại nghe tiếng cửa cuốn trước khi nhấc tấm bảng xuống biến một thao tác đóng tiệm thành khoảnh khắc chia tay.'),
    (3, 9, N'Cú chuyển từ tấm ảnh còn ướt sang hai chị em đứng ngoài con hẻm giữ nguyên hướng nhìn, nối công việc trong tiệm với đời sống ngoài phố.'),
    (3, 10, N'Khoảng im lặng khi hai chị em nhận ra mình nhớ cùng một thói quen của cha là cảnh diễn bằng mắt thuyết phục nhất phim.'),
    (4, 1, N'Buổi sáng lấy hàng qua cửa chớp đủ nhìn ra người trong nhà làm việc cùng nhau đã lâu dù họ đang giận nhau.'),
    (4, 2, N'Mấy chiếc bát úp cạnh vòi nước phản chiếu nắng trưa, giữ được cảm giác oi mà chẳng cần ai than nóng.'),
    (4, 3, N'Đứa bé lách qua hai thùng hàng trong ngõ biết né đúng chỗ có nước nhỏ, một nét sinh hoạt làm khu phố đáng tin.'),
    (4, 4, N'Tiếng xe máy tắt dần trước cửa nhà làm cuộc nói chuyện giữa hai thế hệ bớt ồn và dễ để ý đến những lần ngập ngừng.'),
    (4, 5, N'Cái cách bà hàng xóm đưa túi rau qua khe cửa rồi vờ quên lấy lại rổ cho thấy bà đang tìm cớ quay sang.'),
    (4, 6, N'Cảnh rút chiếc ghế ra khỏi đống đồ sau quầy dựng rất chậm, nhờ vậy mình để ý được phản ứng của người bị mời ngồi.'),
    (4, 7, N'Dãy biển hiệu lên đèn không đồng loạt, khung hình có đúng vẻ một con phố nơi mỗi nhà có giờ sinh hoạt riêng.'),
    (4, 8, N'Người trẻ trong nhà nói dở câu rồi chuyển sang nhấc bình nước, nhìn ra được người đó muốn quan tâm nhưng chưa biết mở lời.'),
    (4, 9, N'Mưa làm tiếng rao trong ngõ ngắn hẳn đi, thay đổi âm thanh ấy đánh dấu thời gian thật tự nhiên.'),
    (4, 10, N'Tấm rèm cửa gác khẽ phồng lên trước khi ai đó chịu mở cửa là một kết thúc cảnh giản dị mà còn đọng lại.'),
    (5, 1, N'Phim quay đủ lâu để thấy ba người chuyền dao, rổ và nồi khác nhịp trong ngày đầu mở quán.'),
    (5, 2, N'Mùi vị món canh được gợi bằng cảnh người mẹ nhấc thìa ra rồi mới tìm lọ gia vị, thay vì dùng lời khen của khách.'),
    (5, 3, N'Chi tiết người cháu ghi lại lượng nước nhưng bà khách cũ chỉ nhớ tiếng nồi khi gần cạn cho thấy hai cách giữ một món ăn.'),
    (5, 4, N'Cái ghế thấp kê bên chạn cho đứa bé leo lên nhìn nồi làm căn bếp có dấu vết của nhiều thế hệ.'),
    (5, 5, N'Khi mưa dồn khách vào trong, mọi người tự dịch mâm giúp nhau và căn quán bỗng có nhịp sống riêng.'),
    (5, 6, N'Đoạn cả ba tranh luận về rau cho vào sau cùng giữ được tiếng xào dưới nền, nghe đúng chất một cuộc cãi nhau giữa giờ bán.'),
    (5, 7, N'Cảnh người nhà lau mặt bàn cùng hướng sau khi đã lỡ lời với nhau là một cách làm hòa dễ tin.'),
    (5, 8, N'Một vị khách chọn chỗ ngồi cũ dù mái còn dột nói được sức nặng của quán với khu phố.'),
    (5, 9, N'Người cháu gắp một miếng ăn thử rồi lẳng lặng hạ lửa, mình thích cách phim cho thấy cậu học được qua tay nghề.'),
    (5, 10, N'Tiếng mưa giảm đúng lúc nồi cuối được nhấc xuống làm đoạn đóng quán trong ngày rất ấm.'),
    (6, 1, N'Mặt nước nhấp nhô ngang ô cửa khiến khu phố cũ hiện ra từng phần, giữ đúng cảm giác khám phá.'),
    (6, 2, N'Dấu gạch bên lề cuốn sổ được nối với một rãnh đá ngay cạnh đường, mình thích những đối chiếu cụ thể như thế.'),
    (6, 3, N'Cảnh thợ lặn giữ dây định hướng khi chui qua khu nhà làm chuyến lặn có sức nặng vật lý.'),
    (6, 4, N'Nhịp thở dưới nước chậm lại khi cô thấy một nét quen trong cuốn sổ, cho người xem tự nhận ra cô đang xúc động.'),
    (6, 5, N'Những cảnh hồ rút xen dấu bùn mới in trên tường làm thời gian trôi rõ mà không cần đưa ngày tháng lên màn hình.'),
    (6, 6, N'Cú lia qua mấy bậc thềm lệch độ cao giúp nhìn ra khu phố từng bám địa hình cũ thế nào.'),
    (6, 7, N'Một bản phác bị nhòe vẫn còn đánh dấu chỗ hàng hiên đổi chiều, chi tiết hữu hình hơn mọi lời kể về người cha.'),
    (6, 8, N'Ánh sáng từ mặt nước chỉ đủ soi một phần chữ trên cửa, làm người xem muốn nhìn sâu vào cùng cô thợ lặn.'),
    (6, 9, N'Phim thay đổi âm lượng tiếng gió khi chuyển từ mép hồ xuống dưới nước, đổi góc nhìn rất liền.'),
    (6, 10, N'Người thợ lặn giữ cuốn sổ xa vũng bùn trong lúc còn đang loay hoay với thiết bị, động tác nhỏ cho thấy nó có giá trị với cô thế nào.'),
    (7, 1, N'Đoạn cô bé chọn giấy nhẹ hơn để bù một chiếc nan tre nặng cho thấy cô thực sự học cách làm diều.'),
    (7, 2, N'Tiếng giấy giật dưới tay ông ở lần thử đầu làm lần thả diều sau hồi hộp hơn.'),
    (7, 3, N'Cảnh người làng nhặt lại cuộn dây từ gác bếp gợi lễ hội đã bị bỏ quên bằng đạo cụ có tuổi.'),
    (7, 4, N'Các cú máy ngang triền núi làm mình hiểu vì sao đứng trên bãi thấp lại khó bắt đúng luồng gió.'),
    (7, 5, N'Cô bé nhìn cánh diều của người khác trước khi sửa thế đứng, một cách kể bằng hành động thay cho lời giải thích.'),
    (7, 6, N'Phim để tay ông chần chừ khi đưa cuộn dây cho cháu, vừa có niềm tin vừa có nỗi lo rất thật.'),
    (7, 7, N'Những cuộc thử diều thất bại có nguyên nhân khác nhau nên hành trình tới lễ hội không bị lặp.'),
    (7, 8, N'Tán cây ở lưng đèo chuyển động trước khi dây diều căng, một dấu hiệu của gió rất đáng để ý.'),
    (7, 9, N'Người ở hai sườn núi vẫy cờ khi chưa nghe được tiếng gọi, chi tiết đơn giản mà đúng với địa hình.'),
    (7, 10, N'Mấy tờ giấy vá đủ màu nổi rõ giữa trời giúp cảnh đông diều vẫn giữ được câu chuyện riêng của hai ông cháu.'),
    (8, 1, N'Giọng Atlas trầm hơn khi chuyển từ loa chung sang kênh riêng, cho thấy anh vẫn phải giữ bình tĩnh trước cả đội.'),
    (8, 2, N'Một ổ khóa bị kẹt khiến Luna đổi cách mở đường ngay trong lúc áp suất giảm, mình thích phần ứng biến cụ thể này.'),
    (8, 3, N'Cảnh Blaze hạ lửa khi B-01 bay ngang làm động tác của hai nhân vật có tương tác rõ.'),
    (8, 4, N'Ánh sáng tím trên mặt Luna đổi theo vị trí các ô kính, cho cảm giác cô đang tiến qua từng khoang thật.'),
    (8, 5, N'Tiếng liên lạc rè được giữ đủ nhỏ để nghe ra cả đoạn thở hổn hển giữa hai câu lệnh.'),
    (8, 6, N'Phần hành động đặt Atlas và Luna ở hai cao độ khác nhau nên mình luôn biết hai người đang che nhau từ đâu.'),
    (8, 7, N'B-01 xoay người soi đường trước lúc báo dữ liệu, một cử chỉ thiết thực hơn cả mấy câu nói đùa.'),
    (8, 8, N'Tiếng kim loại rung lan từ sàn sang thành tàu làm khoang máy có cảm giác đang chịu lực.'),
    (8, 9, N'Cao trào cho đội viên chờ đúng tín hiệu thay vì tự lao lên, nhờ vậy thấy được nhóm đã phối hợp ăn ý hơn.'),
    (8, 10, N'Cảnh tàu nghiêng kéo theo ánh đèn báo quét qua gương mặt từng người, đẹp mà vẫn truyền được mức nguy hiểm.'),
    (9, 1, N'Máy quay áp sát mũ bảo hiểm quá lâu khiến mình bỏ lỡ lúc tay đua chọn vượt phía trong.'),
    (9, 2, N'Phần giải thích luật lá cờ kéo dài ngay trước khi xe vào chặng đáng xem nhất.'),
    (9, 3, N'Đối thủ được cho khá ít cảnh ở gara, nên cú đổi chiến thuật giữa đường đua hơi khó đoán theo đúng nghĩa.'),
    (9, 4, N'Bảng thời gian hiện quá nhanh ở đoạn cuối, dù con số chênh giữa hai xe là thứ mình muốn theo nhất.'),
    (9, 5, N'Đoạn đổi lốp quay rõ tay từng người, nhưng nhạc nền cắt gấp làm mình không kịp cảm nhận nhịp phối hợp.'),
    (9, 6, N'Có lúc tiếng máy lấn bộ đàm, hợp với tốc độ của cảnh nhưng mình muốn nghe trọn quyết định trong pit.'),
    (9, 7, N'Lúc xe chạy qua vệt nước, camera giữ được cả mặt đường và bánh sau nên thấy nguyên nhân trượt rất rõ.'),
    (9, 8, N'Hàng kỹ thuật viên đổi vị trí khi nhận thông báo mưa là cảnh hiếm hoi nói được nhiều về việc cả đội đang làm.'),
    (9, 9, N'Cú máy trên cao đầu chặng cho thấy khoảng trống giữa các xe và làm đoạn bám đuổi dễ theo hơn.'),
    (9, 10, N'Khoảnh khắc tay đua nhấc chân ga trước đỉnh dốc là chi tiết nhỏ nhưng đủ làm mình tin anh hiểu xe.'),
    (10, 1, N'Phim cho nhiều người bắt đầu kể chuyện riêng rồi chuyển ca quá sớm, khiến mình nhớ món họ gọi hơn nội dung họ muốn nói.'),
    (10, 2, N'Đoạn người đầu bếp nhắc lại bí mật đã nghe làm cảnh quầy ăn mất cái tự nhiên vốn có.'),
    (10, 3, N'Câu chuyện khách mang hai phần mì về được mở rất có duyên nhưng chỉ khép lại qua một câu thoại vội.'),
    (10, 4, N'Nhịp lau quầy và xếp ghế lúc gần sáng rất thật, phần chuyển sang cao trào lại đột ngột.'),
    (10, 5, N'Món mì nguội dần khi một người chần chừ trên ghế là hình ảnh đẹp, dù khúc đó nhạc vào hơi nhiều.'),
    (10, 6, N'Mình thích việc khách tự châm thêm trà trong lúc chờ, cảm giác đây là quán họ đã lui tới nhiều năm.'),
    (10, 7, N'Cảnh đầu bếp chia hành thành hai phần trước khi hỏi khách gợi một kiểu quan tâm kín đáo.'),
    (10, 8, N'Có lúc hai thực khách chỉ nghe nhau qua tiếng kéo ghế và gõ đũa, đoạn ít lời ấy là phần phim duyên nhất.'),
    (10, 9, N'Người đầu bếp học cách ngừng hỏi đúng lúc qua từng ca tối, diễn tiến tâm lý này dễ tin.'),
    (10, 10, N'Nồi nước dùng được châm thêm khi cuộc nói chuyện lắng xuống, một nhịp dừng rất hợp với quán ca đêm.'),
    (11, 1, N'Cú quẹo vào đường đèo cũ qua nhanh đến mức mình chưa rõ vì sao cả xe phải chấp nhận tuyến vòng.'),
    (11, 2, N'Một hành khách cứ lặp câu giục tài xế chạy nhanh dù các lần dừng đã cho thấy đường xấu.'),
    (11, 3, N'Cảnh kéo vali qua cửa xe có miếng hài hay nhưng lặp lại lần nữa mà không đổi tình huống.'),
    (11, 4, N'Đường mù sương nhìn đẹp, giá mà toàn cảnh ở mỗi khúc cua giúp hiểu xe đã đi xa tới đâu.'),
    (11, 5, N'Khi cả xe chia chai nước, mình nhận ra vài người đã bắt đầu bớt đề phòng, chỉ tiếc chuyển biến của họ hơi nhanh.'),
    (11, 6, N'Tài xế thử xuống xem mặt đường trước khi gọi mọi người phụ, chi tiết đáng tin nhất trong đoạn mắc kẹt.'),
    (11, 7, N'Tiếng ghế rung và tiếng túi chạm cửa khi xe leo dốc dựng được cái xóc của đường đèo.'),
    (11, 8, N'Mình thích màn cả xe phải hạ giọng để nghe người đi đường chỉ hướng, một khoảnh khắc hợp tác rất tự nhiên.'),
    (11, 9, N'Lúc chuyền đồ qua dãy ghế, khác biệt giữa người ngồi trước và người ngồi cuối tạo được tiếng cười đúng chỗ.'),
    (11, 10, N'Một hành khách giữ hộ túi cho người ban đầu hay cãi mình, chỉ một động tác đủ cho thấy họ đã thân hơn sau chuyến đi.'),
    (12, 1, N'Đoạn một người rời tháp bị cắt ngắn đến mức mình không hiểu họ đã mang theo thiết bị gì để liên lạc.'),
    (12, 2, N'Tiếng còi tàu mất hút quá lâu sau phần mở đầu làm mục tiêu cứu hộ bị nhạt.'),
    (12, 3, N'Nhiều cảnh xung đột giữa hai chị em kết thúc bằng cách bỏ đi, nên chuyện cũ bị nhắc nhiều mà hiếm khi tiến triển.'),
    (12, 4, N'Mấy cú chuyển từ tháp đèn ra mặt biển làm mất dấu con tàu đang ở bên nào của mỏm đá.'),
    (12, 5, N'Bão lên nghe thuyết phục nhờ cửa sắt rung liên tục, dù nhạc nền vào dày khi hai người phải lắng nghe tín hiệu.'),
    (12, 6, N'Khúc đọc hướng gió qua mặt sóng đủ thật để mình quan tâm, giá mà phim cho thấy quyết định đó ảnh hưởng tới tàu.'),
    (12, 7, N'Hai chị em có cách cầm đèn khác nhau trong lúc đi dọc bờ, chi tiết nhỏ giúp phân biệt ai đã quen đường hơn.'),
    (12, 8, N'Khi ánh sáng từ tháp chiếu tới mép đá, địa hình nguy hiểm hiện ra ngay mà không cần lời dẫn.'),
    (12, 9, N'Cảnh cả hai nín thở chờ một tín hiệu đáp giữa hai đợt sóng là đoạn hồi hộp nhất.'),
    (12, 10, N'Đoạn người em bám chặt sợi dây trước khi người chị đưa tín hiệu có nhịp tốt, thấy họ bắt đầu tin nhau qua việc làm.'),
    (13, 1, N'Tuyết chắn lối lên ga là trở ngại lớn, vậy mà phim cho hai chị em băng qua giữa các cảnh như thể không mất công.'),
    (13, 2, N'Đoạn hành khách chia chăn kéo dài nhưng chẳng nói được ai đang có lý do cấp bách để về nhà.'),
    (13, 3, N'Một tấm vé ghi điểm đến được quay gần rồi bỏ quên, tưởng là đầu mối cho một phương án di chuyển.'),
    (13, 4, N'Ga nghe trống rỗng ngay cả khi chật người vì phần âm thanh ít tiếng trò chuyện hay bước chân.'),
    (13, 5, N'Nhân viên ga đổi phương án qua loa mà phim hầu như không cho thấy ai đi kiểm tra đường.'),
    (13, 6, N'Đèn trong phòng chờ đổi từ vàng sang trắng bất chợt ở hai cảnh liên tiếp, làm mình tưởng câu chuyện đã sang hôm khác.'),
    (13, 7, N'Bếp lò tạo được cảm giác rét tương phản, tiếc là cảnh quanh đó chỉ lặp một cuộc tranh cãi.'),
    (13, 8, N'Mình nhớ đôi giày sũng tuyết hơn nhân vật mang nó, vì phim gần như không cho người đó tiếng nói.'),
    (13, 9, N'Biển hướng ra sân ga bị che khuất tạo hình ảnh đẹp nhưng không làm mâu thuẫn của hai chị em tiến thêm.'),
    (13, 10, N'Cảnh nhìn ra đường ray có sức nặng, còn cảnh quay vào phòng chờ trở lại đúng nhịp nói chuyện lúc đầu.'),
    (14, 1, N'Bạn đánh trống tập với miếng gỗ tự kê cho có âm sắc riêng, vậy mà bản diễn cuối nghe như thu ở phòng khác.'),
    (14, 2, N'Phần cả nhóm đi tìm chỗ tránh mưa chưa kịp thấy họ xoay xở đã cắt sang ngày đẹp trời.'),
    (14, 3, N'Các cuộc bàn việc chọn bài gần như toàn gật đầu, khiến ba tính cách lúc giới thiệu nhanh chóng hòa vào nhau.'),
    (14, 4, N'Một tiếng hú từ loa phá hỏng đoạn thử đầu, phim đổi cảnh trước khi nhóm tìm cách xử lý.'),
    (14, 5, N'Bối cảnh sân thượng có nhiều cửa nhà hàng xóm nhìn ra, nhưng phim hiếm khi cho việc tập nhạc chạm tới sinh hoạt của họ.'),
    (14, 6, N'Lúc nhân vật rời buổi tập vì việc gia đình, câu chuyện trở lại tiếng đàn mà không để ai gọi hỏi thăm.'),
    (14, 7, N'Cú máy quay vòng ở buổi diễn làm mình không nhìn rõ lúc ai nhận nhịp của ai.'),
    (14, 8, N'Có một đoạn bass tìm được nhịp rất hay, tiếc là nó biến mất ngay khi giọng hát cất lên.'),
    (14, 9, N'Mình chờ nhóm ghép một bài từ nhiều gu nhạc, cuối cùng chỉ thấy mỗi người làm phần đã được chia sẵn.'),
    (14, 10, N'Khán giả trong chung cư lên sân thượng rất nhanh mà phim không dựng được sự chờ đợi trước buổi diễn.'),
    (15, 1, N'Bản đồ gấp trên tay kiểm lâm xuất hiện nhiều lần mà phim không cho thấy đường qua trạm nằm ở đoạn nào.'),
    (15, 2, N'Dấu cành gãy làm mình nghĩ có người vừa đi qua, cảnh về sau chẳng còn nhắc đến nó.'),
    (15, 3, N'Cảnh lội ngang suối cắt từ bờ này sang bờ kia giữa một cú chuyển, bỏ mất trở ngại có thể làm cuộc tìm kiếm căng hơn.'),
    (15, 4, N'Lúc tiếng máy liên lạc bị nhiễu, khó phân biệt đâu là thứ nhân vật nghe được và đâu là nhạc chèn cho người xem giật mình.'),
    (15, 5, N'Mấy dấu mũi tên trên thân cây nằm ở độ cao khác nhau nhưng sự khác biệt chẳng có vai trò gì trong cách giải.'),
    (15, 6, N'Người kiểm lâm mang nhiều dụng cụ hữu dụng mà chủ yếu vẫn tìm đường bằng cách đi thẳng tới dấu tiếp theo.'),
    (15, 7, N'Sương che khuất một cột quan trắc trong cảnh mở đầu rất đẹp, về sau phim dùng gần như cùng khung hình cho nhiều chỗ khác nhau.'),
    (15, 8, N'Cuộc gọi đầu tiên ngắt đúng lúc tên trạm được nhắc có hứa hẹn, nhưng phần báo tin tiếp theo lại giải thích rất vội.'),
    (15, 9, N'Mình muốn thấy việc hết pin đèn có hậu quả, phim cho nhân vật đổi đèn dễ đến mức chi tiết này thành thừa.'),
    (15, 10, N'Âm vọng giữa các hàng cây dựng được không khí âm u, còn các lần tìm được dấu tiếp theo lại có cùng một nhịp.'),
    (16, 1, N'Khung cửa có bóng in từ phía đối diện, rồi cảnh sau đổi nguồn sáng mà không tạo ra một suy luận nào.'),
    (16, 2, N'Mấy lần nhân vật hỏi ai vừa gọi chỉ chứng minh cả nhóm chưa biết gì, không làm tình trạng thay đổi.'),
    (16, 3, N'Chiếc điện thoại hết pin đúng lúc cần gọi, một trục trặc quen thuộc mà phim chẳng chuẩn bị từ trước.'),
    (16, 4, N'Đường dây điện trong hành lang được quay như manh mối nhưng chỉ dùng để báo thêm một cảnh tắt đèn.'),
    (16, 5, N'Lời nói nhỏ giữa hai người bị tiếng nền ép xuống đến mức phải căng tai mới bắt được một câu quan trọng.'),
    (16, 6, N'Cảnh một người cố thức canh cửa đáng sợ hơn mấy cảnh hù sau đó vì mình thực sự nghe được tiếng thở của họ.'),
    (16, 7, N'Phim bỏ mất đoạn các nhân vật kiểm tra lại kinh nghiệm từ lần trước nên sai lầm cứ quay về chỗ cũ.'),
    (16, 8, N'Một chiếc chìa khóa được giấu rất kỹ, đến khi cần lại có lối khác dễ hơn làm cả tình tiết mất ý nghĩa.'),
    (16, 9, N'Ánh đèn từ đầu cầu thang tạo một hình ảnh tốt, phần di chuyển nối sau đó không cho thấy khoảng cách tới cửa.'),
    (16, 10, N'Cả đêm gần như chỉ có một loại tiếng động bất ngờ, làm mình nhận ra nhịp dựng sớm hơn nhận ra nguy hiểm.'),
    (17, 1, N'Kỹ sư ghi thời điểm phát sóng rất cẩn thận ở đầu, nhưng bảng giờ không còn được dùng để dự đoán lần thu kế.'),
    (17, 2, N'Trận mưa sao băng được dựng lộng lẫy, còn tín hiệu kỳ lạ chỉ xuất hiện như một vệt trên màn hình rất khó đọc.'),
    (17, 3, N'Một đoạn ghi bị cắt cụt làm mình mong anh sẽ ghép lại bằng hai lần thu, rốt cuộc lời thoại giải nghĩa thay.'),
    (17, 4, N'Chuyện mưa gió làm nghiêng cột ăng-ten bỗng biến mất khi cảnh chuyển vào phòng máy.'),
    (17, 5, N'Bộ phận thu phát đặt bên bến tàu có thể nối bí ẩn với đời sống trên đảo, phim lại để căn phòng cô lập gần như suốt buổi.'),
    (17, 6, N'Nhân vật sửa bộ chỉnh tần liên tục mà người xem không được nghe trước và sau khác nhau đến đâu.'),
    (17, 7, N'Mình khó tin kỹ sư lại bỏ qua mốc thời gian do chính mình ghi chỉ để đuổi theo một tiếng nhiễu mới.'),
    (17, 8, N'Nhạc điện tử nổi quá lớn lúc dữ liệu bắt đầu thay đổi, che luôn âm thanh đáng nghe nhất của bộ phim.'),
    (17, 9, N'Một đường chỉ hướng trên sơ đồ bờ đảo xuất hiện thoáng qua rồi chẳng giúp giải thích nguồn sóng.'),
    (17, 10, N'Khoảng tối giữa hai trận sao băng đẹp, nhưng nhân vật dùng phần lớn thời gian đó để nhắc lại điều ta đã biết.'),
    (18, 1, N'Chú đom đóm tập bay qua bụi cỏ rồi được đẩy ngay vào cuộc đua, thiếu bước thử khó hơn để thấy chú tiến bộ.'),
    (18, 2, N'Hiệu ứng sáng nhấp nháy đồng loạt làm mình khó nhận ra ai vừa tụt lại ở khúc quanh.'),
    (18, 3, N'Bạn đồng hành được giới thiệu như người dẫn đường, nhưng lúc khó nhất lại chỉ có mặt để cổ vũ.'),
    (18, 4, N'Chặng bay thấp sát hồ có thể rất hồi hộp nếu phim cho thấy vạch đường đua và chiều gió.'),
    (18, 5, N'Một đoạn đêm tối khiến xóm phải thắp thêm đèn, hậu quả đó biến mất ngay khi camera trở lại cuộc đua.'),
    (18, 6, N'Nhiều đối thủ dừng để chọc chú đom đóm bằng cùng một miếng hài, mình muốn thấy họ có cách bay khác nhau hơn.'),
    (18, 7, N'Âm thanh của cánh được làm vui tai, nhưng ở chặng cuối tất cả hòa thành tiếng nhạc lớn.'),
    (18, 8, N'Nhân vật được thông báo thêm luật ngay trước từng chặng thay vì tự tính trong giới hạn đã biết.'),
    (18, 9, N'Mình mong nỗi sợ bóng tối làm chú chọn đường bay khác, phim lại dùng nó chủ yếu để kéo một vài cảnh cười.'),
    (18, 10, N'Ánh sáng phủ mặt hồ là điểm nhìn đẹp hiếm hoi, phần trao đổi sau mỗi chặng chỉ đọc lại thứ hạng đã đoán được.'),
    (19, 1, N'Tờ nhạc viết tay có thế mạnh là mỗi nét sửa có thể nói về người viết, phim gần như chỉ dùng làm lý do để hỏi đường.'),
    (19, 2, N'Cảnh cả dàn nhạc ghép từng phần chưa kịp nghe ra giai điệu đã cắt sang bến phà kế tiếp.'),
    (19, 3, N'Cô thợ đàn nhận ra một dây đàn bị căng sai, nhưng kỹ năng ấy chẳng đóng góp gì vào cuộc tìm tác giả.'),
    (19, 4, N'Một nhân vật ở bến kể từng nghe đoạn nhạc giống vậy, rồi câu chuyện đổi hướng mà không để học sinh thử chơi lại.'),
    (19, 5, N'Nhạc nền thường cất lên trước lúc dàn nhạc bắt đầu, thành ra mình khó nghe được những khác biệt từ việc tập chung.'),
    (19, 6, N'Con phà có nhiều chỗ để các nhân vật tương tác mà phần lớn chỉ được quay làm cảnh đi qua sông.'),
    (19, 7, N'Mấy cảnh hỏi cùng một câu ở hai bến chỉ khác người trả lời, khiến nửa sau chậm hơn cần thiết.'),
    (19, 8, N'Cảnh mang đàn xuống cầu tàu có cảm giác lỉnh kỉnh rất thật, tiếc là trở ngại được bỏ qua ngay sau đó.'),
    (19, 9, N'Điệp khúc được đặt như một điều bí ẩn, nhưng phim bật cả bản khá sớm làm phần tìm hiểu còn lại bớt hấp dẫn.'),
    (19, 10, N'Cô thợ đàn và học sinh dành nhiều thời gian đi lại hơn làm việc cùng nhau, mình không thấy quan hệ của họ sâu thêm.'),
    (20, 1, N'Đồng hồ đếm xuống trong một góc xa, nhưng phim liên tục thay cảnh mà không cho thấy thời gian đã mất bao nhiêu.'),
    (20, 2, N'Đoạn gọi lại nguồn tin dừng ở một câu hỏi rất dễ, làm quy trình xác thực mất sức thuyết phục.'),
    (20, 3, N'Cô biên tập viên đặt vấn đề bằng chứng rồi đổi ý gần như ngay lập tức, bỏ mất xung đột hay nhất của bản tin.'),
    (20, 4, N'Một camera hướng ra cầu ghi được sương phủ, đáng ra ê-kíp phải tìm cách đối chiếu góc nhìn ấy với lời người gọi.'),
    (20, 5, N'Tiếng nhạc căng thẳng dâng lên cả lúc người dẫn còn đang đọc thông tin bình thường, làm hai giai đoạn giống hệt nhau.'),
    (20, 6, N'Cuộc trao đổi với trực ban chỉ thoáng qua, vậy mà nó được dùng như cơ sở đủ chắc cho một quyết định lớn.'),
    (20, 7, N'Lúc bật đèn lên sóng, mình biết nhân vật đã chọn rồi nhưng phim chưa cắt nghĩa anh cân nhắc nguy cơ đưa tin sai ra sao.'),
    (20, 8, N'Những cú cắt sang mặt cầu ngày một dồn dập trong khi dấu vết nhìn thấy gần như không thay đổi.'),
    (20, 9, N'Mục tiêu cứu người trên cầu đáng ra rất rõ, nhưng phim hiếm khi cho biết giao thông phía ngoài phòng thu đang diễn biến thế nào.'),
    (20, 10, N'Kịch bản nêu một thời hạn chặt rồi dành quá nhiều thời lượng cho phản ứng của nhân vật đứng ngoài việc kiểm chứng.');

-- Mỗi cặp nhận xét về cùng phim xuất hiện một lần; năm bài cuối cặp đối diện có thêm chi tiết thứ ba.
INSERT @Reviews (Title, Reviewer, Rating, Content)
SELECT profile.Title, position.ReviewerNo + 6,
    CASE WHEN position.ReviewerNo > 50 - profile.FiveStars THEN 5
         WHEN position.ReviewerNo > 50 - profile.FiveStars - profile.FourStars THEN 4
         WHEN position.ReviewerNo > 50 - profile.FiveStars - profile.FourStars - profile.ThreeStars THEN 3
         WHEN position.ReviewerNo > 50 - profile.FiveStars - profile.FourStars - profile.ThreeStars - profile.TwoStars THEN 2
         ELSE 1 END,
    CONCAT(firstNote.Content, N' ', nextNote.Content,
        CASE WHEN pairing.StepNo = 5 AND firstNote.NoteNo > 5 THEN CONCAT(N' ', thirdNote.Content) END)
FROM @Profiles AS profile
JOIN @Notes AS firstNote ON firstNote.ProfileId = profile.Id
CROSS JOIN (VALUES (1), (2), (3), (4), (5)) AS pairing (StepNo)
CROSS APPLY (VALUES ((firstNote.NoteNo - 1) * 5 + pairing.StepNo)) AS position (ReviewerNo)
JOIN @Notes AS nextNote ON nextNote.ProfileId = profile.Id
    AND nextNote.NoteNo = (firstNote.NoteNo + pairing.StepNo - 1) % 10 + 1
JOIN @Notes AS thirdNote ON thirdNote.ProfileId = profile.Id
    AND thirdNote.NoteNo = (firstNote.NoteNo + 6) % 10 + 1;

IF (SELECT COUNT(*) FROM @Profiles) <> 20 OR EXISTS (
    SELECT 1 FROM @Profiles AS p
    WHERE (SELECT COUNT(*) FROM @Reviews AS r WHERE r.Title = p.Title AND r.Reviewer > 6) <> 50
)
    THROW 50003, N'Đợt 3 phải có 50 đánh giá cho từng phim trong danh mục.', 1;

IF (SELECT COUNT(*) FROM @Reviews WHERE Reviewer <= 3) <> 50
    OR (SELECT COUNT(*) FROM @Reviews WHERE Reviewer BETWEEN 4 AND 6) <> 50
    OR (SELECT COUNT(DISTINCT Content) FROM @Reviews) <> 1100
    THROW 50001, N'Cần đúng 1.100 đánh giá với nội dung riêng biệt qua ba đợt.', 1;

BEGIN TRANSACTION;

DECLARE @CinemaId int = (SELECT Id FROM dbo.Cinemas WHERE Code = N'HN01');
IF @CinemaId IS NULL OR (SELECT COUNT(*) FROM dbo.Movies) <> 20 OR EXISTS (
    SELECT 1 FROM (SELECT DISTINCT Title FROM @Reviews) AS r
    WHERE (SELECT COUNT(*) FROM dbo.Movies AS m WHERE m.Title = r.Title) <> 1
)
    THROW 50002, N'Cần có rạp HN01 và đầy đủ 20 phim trong danh mục demo.', 1;

DECLARE @Now datetime2 = SYSUTCDATETIME();
DECLARE @Reviewers table (Number int PRIMARY KEY, Code nvarchar(30), FullName nvarchar(100), Phone nvarchar(20));
INSERT @Reviewers VALUES
    (1, N'RVNEW01', N'Khán giả mẫu 01', N'0109000051'),
    (2, N'RVNEW02', N'Khán giả mẫu 02', N'0109000052'),
    (3, N'RVNEW03', N'Khán giả mẫu 03', N'0109000053'),
    (4, N'RVNEW04', N'Khán giả mẫu 04', N'0109000054'),
    (5, N'RVNEW05', N'Khán giả mẫu 05', N'0109000055'),
    (6, N'RVNEW06', N'Khán giả mẫu 06', N'0109000056');

INSERT @Reviewers (Number, Code, FullName, Phone)
SELECT reviewer.Reviewer, CONCAT(N'RVDIST', number.Suffix), CONCAT(N'Khán giả mẫu đợt 3 số ', number.Suffix),
    CONCAT(N'01095000', number.Suffix)
FROM (SELECT DISTINCT Reviewer FROM @Reviews WHERE Reviewer > 6) AS reviewer
CROSS APPLY (VALUES (RIGHT(CONCAT(N'0', reviewer.Reviewer - 6), 2))) AS number (Suffix);

INSERT dbo.Members (Code, FullName, Phone, Points, CreatedAtUtc)
SELECT d.Code, d.FullName, d.Phone, 0, @Now
FROM @Reviewers AS d
WHERE NOT EXISTS (SELECT 1 FROM dbo.Members AS m WHERE m.Code = d.Code);

DECLARE @Added table (MovieId int);
INSERT dbo.MovieReviews (CinemaId, MovieId, MemberId, Rating, Content, IsSpoiler, IsToxic, Status, Sentiment, CreatedAtUtc)
OUTPUT inserted.MovieId INTO @Added
SELECT @CinemaId, movie.Id, member.Id, r.Rating, r.Content, 0, 0, N'Approved',
    CASE WHEN r.Rating >= 4 THEN N'Positive' WHEN r.Rating = 3 THEN N'Neutral' ELSE N'Negative' END, @Now
FROM @Reviews AS r
JOIN @Reviewers AS d ON d.Number = r.Reviewer
JOIN dbo.Members AS member ON member.Code = d.Code
JOIN dbo.Movies AS movie ON movie.Title = r.Title
WHERE NOT EXISTS (
    SELECT 1 FROM dbo.MovieReviews AS existing WHERE existing.MovieId = movie.Id AND existing.MemberId = member.Id
);

UPDATE dbo.Movies SET ReviewVersion = ReviewVersion + 1
WHERE Id IN (SELECT MovieId FROM @Added);

COMMIT TRANSACTION;
SELECT COUNT(*) AS AddedReviews, COUNT(DISTINCT MovieId) AS AffectedMovies FROM @Added;

WITH Scores AS (
    SELECT movie.Title, COUNT(*) AS PublicReviews,
        CAST(AVG(CAST(review.Rating AS decimal(4, 2))) AS decimal(4, 2)) AS AverageRating,
        SUM(CASE WHEN d.Number > 6 THEN 1 ELSE 0 END) AS ThirdBatchReviews,
        CAST(AVG(CASE WHEN d.Number > 6 THEN CAST(review.Rating AS decimal(4, 2)) END) AS decimal(4, 2)) AS ThirdBatchAverage
    FROM dbo.Movies AS movie
    JOIN dbo.MovieReviews AS review ON review.MovieId = movie.Id
    JOIN dbo.Members AS member ON member.Id = review.MemberId
    LEFT JOIN @Reviewers AS d ON d.Code = member.Code
    WHERE review.Status = N'Approved' AND review.IsToxic = 0
    GROUP BY movie.Title
)
SELECT DENSE_RANK() OVER (ORDER BY AverageRating DESC) AS Rank, Title, PublicReviews, AverageRating,
    ThirdBatchReviews, ThirdBatchAverage
FROM Scores
ORDER BY AverageRating DESC, Title;
