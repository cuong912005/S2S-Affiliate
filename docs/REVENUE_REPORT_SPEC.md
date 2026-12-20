# Đặc tả nghiệp vụ xem báo cáo doanh thu

## 1. Nhu cầu sử dụng

- **Admin** cần biết trong kỳ từng advertiser, chiến dịch và publisher tạo ra bao nhiêu đơn hàng, doanh thu, tiền hoàn và hoa hồng. Admin cần truy ngược từ tổng doanh thu đến đúng đơn và dòng hàng để kiểm tra chênh lệch.
- **Advertiser** cần so sánh hiệu quả các chiến dịch của mình, xác định publisher mang lại doanh thu, kiểm tra sản phẩm bán ra và khoản hoa hồng phải trả. Khi đối soát, advertiser cần thấy mã đơn, ngày bán, trạng thái duyệt, số lượng, giá bán, giảm giá, hoàn tiền và giá trị ghi nhận.
- **Publisher** cần theo dõi đơn mình giới thiệu, chiến dịch tạo thu nhập, hoa hồng còn được ghi nhận sau điều chỉnh/hoàn tiền và trạng thái của các đơn trong kỳ.

## 2. Danh mục báo cáo

| Loại báo cáo | Đơn vị một dòng | Mục đích |
|---|---|---|
| Tổng hợp doanh thu theo chiến dịch | Chiến dịch và tiền tệ | So sánh doanh thu, hoa hồng, số đơn |
| Tổng hợp doanh thu theo publisher | Publisher và tiền tệ | So sánh hiệu quả các đối tác |
| Chi tiết doanh thu chiến dịch | Dòng hàng của một đơn, ưu tiên nhóm chiến dịch | Kiểm tra từng SKU và khoản doanh thu |
| Chi tiết doanh thu publisher | Dòng hàng của một đơn, ưu tiên nhóm publisher | Đối chiếu giao dịch và hoa hồng |

Các báo cáo tổng hợp cho phép thay đổi nhóm theo advertiser, chiến dịch, publisher, cặp chiến dịch–publisher, đơn hàng hoặc sản phẩm. Mỗi dòng tổng hợp có thao tác xem các đơn tương ứng; từ một đơn có thể mở danh sách hàng. Các báo cáo chi tiết cho phép nhóm lại theo các chiều tổng hợp và xem trực tiếp các dòng hàng.

## 3. Luồng chính

1. Người dùng mở Báo cáo, chọn một trong bốn loại báo cáo doanh thu.
2. Chọn kỳ theo ngày bắt đầu và kết thúc (bao gồm cả hai ngày, UTC). Mặc định 30 ngày gần nhất.
3. Lọc theo tên/mã chiến dịch, advertiser, publisher, mã đơn, mã/tên hàng, danh mục, trạng thái đơn và tiền tệ. Bộ lọc được áp dụng trên toàn bộ kỳ ở server trước khi phân trang.
4. Hệ thống xác định phạm vi dữ liệu theo tài khoản đăng nhập, đọc bảng báo cáo và trả về grid, số dòng, tổng toàn kỳ đã lọc theo từng tiền tệ, thời điểm bản ghi mới nhất được cập nhật.
5. Người dùng sắp xếp cột, thay đổi cột nhóm, chuyển trang hoặc mở một nhóm để xem đơn. Từ dòng đơn hàng bấm xem hàng hóa; giữ kỳ, bộ lọc và phạm vi của nhóm trước.
6. Người dùng quay lại cấp trước hoặc xóa bộ lọc, làm mới số liệu. Grid có trạng thái đang tải, rỗng và lỗi; thông báo dữ liệu đồng bộ bất đồng bộ được hiển thị ngay trên báo cáo.
7. Người dùng có thể xuất toàn bộ grid theo bộ lọc và nhóm đang chọn sang CSV, XLSX hoặc PDF thông qua tác vụ nền. Tệp đọc một snapshot nhất quán khi worker bắt đầu xuất, với giới hạn ngày tạo đơn tại thời điểm yêu cầu. Quyền và phạm vi xuất được xác định lại từ chủ sở hữu tác vụ đã lưu.

## 4. Dữ liệu và quy tắc tính tiền

Grid tổng hợp hiển thị chiều nhóm, tiền tệ, số đơn, số đơn ghi nhận doanh thu, số lượng hàng, giá trị đơn còn lại, tiền đã hoàn, doanh thu ghi nhận và hoa hồng ghi nhận. Grid đơn hàng bổ sung mã đơn, ngày chuyển đổi, chiến dịch, advertiser, publisher, trạng thái. Grid dòng hàng bổ sung SKU, tên hàng, danh mục, số lượng, đơn giá, giảm giá, thành tiền hàng gốc và các khoản phân bổ từ đơn. Cột được nhóm theo thông tin đối tác, đơn hàng, hàng hóa và tài chính.

- Một đơn được định danh bằng conversion ID; mã đơn hiển thị do advertiser gửi và có thể trùng giữa các chiến dịch. Số đơn là COUNT DISTINCT conversion ID, kể cả khi đơn chứa nhiều SKU.
- Doanh thu ghi nhận là giá trị OrderAmount hiện tại của đơn đã duyệt, đã thanh toán hoặc hoàn một phần. Hoa hồng theo giá trị CommissionAmount hiện tại của cùng các trạng thái. OrderAmount đã giảm khi hoàn tiền; RefundedAmount là tổng tiền hoàn lũy kế. Các trạng thái khác vẫn có thể xem chi tiết, doanh thu và hoa hồng ghi nhận bằng 0.
- Báo cáo theo ngày phát sinh đơn và trạng thái hiện tại, có thể thay đổi khi đơn cũ được duyệt hay hoàn tiền. Đây là báo cáo kinh doanh theo kỳ phát sinh, chưa phải sổ kế toán lịch sử tại ngày khóa sổ.
- Các khoản cấp đơn được phân bổ cho các dòng có cùng tiền tệ với đơn theo tỷ trọng LineAmount (sau giảm giá). Nếu tổng trọng số bằng 0, chia đều giữa các dòng cùng tiền tệ. Làm tròn theo phần lũy kế tới 2 chữ số thập phân để tổng phân bổ bằng chính xác tiền cấp đơn. Dữ liệu gốc từng dòng và khoản phân bổ hiển thị riêng. Các dòng khác tiền tệ vẫn hiện thông tin hàng gốc, có giá trị phân bổ bằng 0. Nếu đơn không có dòng phù hợp, bổ sung dòng phi hàng hóa “Giá trị đơn chưa phân bổ” để giữ đủ tổng tiền. Đây là phân bổ phục vụ báo cáo vì hệ thống chưa lưu chi tiết hoàn tiền theo SKU.
- Tiền cấp đơn luôn tổng hợp riêng theo currency của đơn. Tiền gốc của hàng có currency riêng. Tổng toàn kỳ tính từ toàn bộ dữ liệu đã lọc, không cộng số đơn của từng nhóm sản phẩm. Các bộ lọc hàng hóa chỉ tính phần tiền phân bổ cho những dòng phù hợp.

## 5. Phân quyền

Admin xem toàn bộ, advertiser chỉ xem chiến dịch thuộc mình, publisher chỉ xem đơn được quy cho tài khoản mình. Server gắn phạm vi quyền cho tất cả cấp nhóm và drill-down. ID, tên, bộ lọc và drill-down từ client không mở rộng quyền. Các đơn chưa có publisher được hiển thị thành nhóm “Chưa có publisher” khi được phép.

## 6. Thiết kế dữ liệu báo cáo

| Bảng | Grain và nội dung |
|---|---|
| report_campaigns | Một chiến dịch, mã/tên và advertiser ID |
| report_partners | Một đối tác, ID và tên hiển thị |
| report_orders | Một conversion, ngày phát sinh, sở hữu, trạng thái, giá trị đơn, hoàn, hoa hồng, tiền tệ, thời điểm tạo và chiếu |
| report_order_items | Một dòng hàng hoặc dòng giá trị chưa phân bổ, liên kết conversion, thông tin hàng hóa và các khoản tiền cấp đơn phân bổ |
| report_click_facts | Một click; phục vụ báo cáo lưu lượng đã có |
| report_order_pending | Hàng đợi bền vững khóa theo conversion ID, thời điểm ghi nhận, số lần lỗi và lịch thử lại |

Các bảng báo cáo độc lập với khóa ngoại của các bảng giao dịch. Chỉ worker chiếu dữ liệu và trigger đồng bộ chiều/click được đọc ghi nguồn. API xem và xuất báo cáo sử dụng các bảng/view báo cáo; nếu bản ghi chưa được chiếu thì chưa xuất hiện trên báo cáo. Các view cũ giữ hợp đồng cột để các màn hình cũ cùng dùng read model này. Dữ liệu chiến dịch/đối tác phục vụ hiển thị lấy từ chiều báo cáo, cập nhật theo tên hiện tại.

## 7. Độ tin cậy và nhất quán cuối cùng

- Trigger database ghi yêu cầu chiếu khi insert/update/delete conversion hoặc conversion item trong cùng transaction của nghiệp vụ. Bao phủ cả postback tạo đơn, duyệt, chống gian lận, đối soát, hóa đơn, hoàn và sửa hàng. Một conversion được gộp thành một công việc. Sự kiện Kafka thay đổi conversion hiện có cũng yêu cầu chiếu lại, bao gồm khi giao lại hoặc đến sai thứ tự.
- Worker báo cáo lấy công việc đến hạn bằng khóa hàng SKIP LOCKED, đọc trạng thái nguồn đã commit, ghi cả header và toàn bộ chi tiết của conversion trong cùng transaction, xóa yêu cầu sau khi chiếu thành công. Ghi lại theo khóa chính, chiếu trạng thái mới nhất, không cộng dồn theo sự kiện.
- Khi nguồn thay đổi trong lúc worker đang chiếu, transaction nguồn phải ghi lại yêu cầu trước khi commit. Nếu worker dừng hoặc transaction lỗi, công việc vẫn tồn tại. Lỗi từng đơn được lưu số lần thử và lịch thử lại, các đơn khác tiếp tục được xử lý. Có thể theo dõi độ dài và tuổi của backlog từ report_order_pending.
- Trigger duy trì dimension và click fact trong transaction nguồn. Migration tạo dữ liệu dimension/click hiện có và enqueue toàn bộ đơn lịch sử; trong thời gian xử lý backfill, báo cáo có thể chưa đủ dữ liệu. Khi hết backlog, báo cáo thống nhất với nguồn.
- Một lần tải grid đọc trang, tổng và số dòng từ cùng snapshot SQL. Các lần tải/drill-down có thể thấy bản chiếu mới. Tách theo tiền tệ, phân trang có thứ tự ổn định, không dựa trên dữ liệu đã lọc cục bộ ở browser.

API `POST /api/v1/reports/revenue-grid` nhận kỳ, chiều nhóm, bộ lọc và cấu hình trang/sắp xếp. Tệp xuất sử dụng `POST /api/v1/reports/export` với loại `<role>:revenue-grid` và đối tượng `grid` tương ứng. Các API báo cáo hiệu quả cũ tiếp tục truy vấn các view báo cáo.

## 8. Tiêu chí nghiệm thu

- Đơn hai dòng hàng xuất hiện đúng hai dòng trong chi tiết; tổng hợp đơn chỉ đếm một lần. Tổng doanh thu/hoa hồng phân bổ bằng số cấp đơn, kể cả sau hoàn một phần.
- Tổng hợp chiến dịch → nhóm đơn → chi tiết hàng giữ đúng phạm vi. Cả chiều advertiser, publisher và sản phẩm có thể dùng để nhóm/lọc.
- Các trạng thái không ghi nhận doanh thu không làm tăng doanh thu/hoa hồng. Hai loại tiền được hiển thị thành các tổng riêng.
- Đơn mới chưa chiếu không xuất hiện. Rollback nguồn không tạo yêu cầu mồ côi. Worker chạy lại sau lỗi, Kafka trùng/lệch thứ tự và cập nhật đồng thời không làm mất dữ liệu hoặc nhân đôi tiền.
- Không đọc bảng nghiệp vụ trong query xem/xuất báo cáo. Advertiser/publisher không thể xem dữ liệu ngoài phạm vi qua bộ lọc hay drill-down.
